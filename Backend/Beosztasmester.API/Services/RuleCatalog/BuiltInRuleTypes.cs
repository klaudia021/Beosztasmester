using System.Text.Json;
using Beosztasmester.Models.Validation;

namespace Beosztasmester.Services.RuleCatalog;

public sealed class CoverageRule : RuleTypeDefinition
{
    public override string Code => "H1";
    public override string Key => "COVERAGE";
    public override string Name => "Coverage by date, shift and skill";
    public override string ParameterSchema => """{"type":"object","properties":{},"additionalProperties":false}""";
    public override bool DefaultIsHard => true;
    public override string DescriptionHu => "A műszaknapon, műszakonként és kompetenciánként legalább az előírt létszám teljesül.";

    public override IReadOnlyList<RosterRuleViolation> Evaluate(
        IReadOnlyList<RosterAssignment> roster, RuleConfiguration rule,
        RosterValidationContext context, ValidationScope? scope)
    {
        var violations = new List<RosterRuleViolation>();
        foreach (var demand in context.Demand)
        {
            if (scope?.CoverageCells is not null &&
                !scope.CoverageCells.Contains((demand.Date, demand.ShiftType)))
                continue;
            var assigned = roster.Count(item =>
                item.Date == demand.Date && item.ShiftType == demand.ShiftType &&
                (demand.Skill is null ||
                 context.Employees.TryGetValue(item.EmployeeId, out var employee) &&
                 employee.Skills.Contains(demand.Skill)) &&
                IsInScope(item, rule, context));
            if (assigned < demand.Minimum)
                violations.Add(Violation(rule, Key, null, demand.Date, demand.ShiftType,
                    $"{demand.Date:yyyy-MM-dd}: {demand.ShiftType} műszakban {demand.Skill ?? "kompetencia nélkül"} kompetenciából {demand.Minimum} fő szükséges, jelenleg {assigned} van."));
        }
        return violations;
    }
}

public sealed class OneShiftPerDayRule : RuleTypeDefinition
{
    public override string Code => "H2";
    public override string Key => "MAX_ONE_SHIFT_PER_DAY";
    public override string Name => "At most one shift per employee per day";
    public override string ParameterSchema => """{"type":"object","properties":{},"additionalProperties":false}""";
    public override bool DefaultIsHard => true;
    public override string DescriptionHu => "Egy dolgozó egy naptári napon legfeljebb egy műszakot kap.";

    public override IReadOnlyList<RosterRuleViolation> Evaluate(
        IReadOnlyList<RosterAssignment> roster, RuleConfiguration rule,
        RosterValidationContext context, ValidationScope? scope) =>
        Select(roster, rule, context, scope)
            .GroupBy(item => new { item.EmployeeId, item.Date })
            .Where(group => group.Count() > 1)
            .Select(group => Violation(rule, Key, group.Key.EmployeeId, group.Key.Date, null,
                $"{group.Key.Date:yyyy-MM-dd}: a dolgozóhoz egynél több műszak tartozik."))
            .ToArray();
}

public sealed class MinimumRestRule : RuleTypeDefinition
{
    public override string Code => "H3";
    public override string Key => "MIN_REST_HOURS";
    public override string Name => "Minimum rest between shifts";
    public override string ParameterSchema => """{"type":"object","properties":{"hours":{"type":"integer","minimum":0,"maximum":48,"default":11}},"additionalProperties":false}""";
    public override bool DefaultIsHard => true;
    public override string DescriptionHu => "Két egymást követő műszak között legalább {hours} óra pihenőidő szükséges.";

    public override IReadOnlyList<RosterRuleViolation> Evaluate(
        IReadOnlyList<RosterAssignment> roster, RuleConfiguration rule,
        RosterValidationContext context, ValidationScope? scope)
    {
        var hours = Integer(Parameters(rule), "hours", 11);
        var threshold = TimeSpan.FromHours(hours);
        var violations = new List<RosterRuleViolation>();
        foreach (var employeeAssignments in Select(roster, rule, context, scope)
                     .Where(item => context.ShiftTypes.ContainsKey(item.ShiftType))
                     .GroupBy(item => item.EmployeeId))
        {
            var ordered = employeeAssignments.OrderBy(item => ShiftStart(item, context)).ToArray();
            for (var index = 1; index < ordered.Length; index++)
            {
                var previousEnd = ShiftEnd(ordered[index - 1], context);
                var nextStart = ShiftStart(ordered[index], context);
                if (nextStart - previousEnd < threshold)
                {
                    var restHours = Math.Max(0, (nextStart - previousEnd).TotalHours);
                    violations.Add(Violation(rule, Key, employeeAssignments.Key, ordered[index].Date,
                        ordered[index].ShiftType,
                        $"{ordered[index].Date:yyyy-MM-dd}: a két műszak közötti pihenő {restHours:0.##} óra, az előírt minimum {hours} óra."));
                }
            }
        }
        return violations;
    }
}

public sealed class CompetencyRule : RuleTypeDefinition
{
    public override string Code => "H4";
    public override string Key => "COMPETENCY_AND_ALLOWED_SHIFT";
    public override string Name => "Competency and allowed shift type";
    public override string ParameterSchema => """{"type":"object","properties":{},"additionalProperties":false}""";
    public override bool DefaultIsHard => true;
    public override string DescriptionHu => "A dolgozó csak a számára engedélyezett műszaktípusban és megfelelő kompetenciával dolgozhat.";

    public override IReadOnlyList<RosterRuleViolation> Evaluate(
        IReadOnlyList<RosterAssignment> roster, RuleConfiguration rule,
        RosterValidationContext context, ValidationScope? scope)
    {
        var result = new List<RosterRuleViolation>();
        foreach (var assignment in Select(roster, rule, context, scope))
        {
            if (!context.Employees.TryGetValue(assignment.EmployeeId, out var employee))
            {
                result.Add(Violation(rule, Key, assignment.EmployeeId, assignment.Date, assignment.ShiftType,
                    $"{assignment.Date:yyyy-MM-dd}: a hozzárendelés nem létező dolgozóra mutat."));
                continue;
            }
            if (!context.ShiftTypes.ContainsKey(assignment.ShiftType))
                result.Add(Violation(rule, Key, assignment.EmployeeId, assignment.Date, assignment.ShiftType,
                    $"{assignment.Date:yyyy-MM-dd}: a(z) {assignment.ShiftType} műszaktípus nem ismert."));
            if (employee.AllowedShiftTypes is not null &&
                !employee.AllowedShiftTypes.Contains(assignment.ShiftType))
                result.Add(Violation(rule, Key, assignment.EmployeeId, assignment.Date, assignment.ShiftType,
                    $"{assignment.Date:yyyy-MM-dd}: a dolgozó nem jogosult a(z) {assignment.ShiftType} műszaktípusra."));

            var matchingSkillDemands = context.Demand.Where(demand =>
                demand.Date == assignment.Date && demand.ShiftType == assignment.ShiftType &&
                demand.Skill is not null).ToArray();
            if (matchingSkillDemands.Length > 0 &&
                !matchingSkillDemands.Any(demand => employee.Skills.Contains(demand.Skill!)))
                result.Add(Violation(rule, Key, assignment.EmployeeId, assignment.Date, assignment.ShiftType,
                    $"{assignment.Date:yyyy-MM-dd}: a dolgozó nem rendelkezik a műszakhoz előírt kompetenciával."));
        }
        return result;
    }
}

public sealed class UnavailabilityRule : RuleTypeDefinition
{
    public override string Code => "H5";
    public override string Key => "RESPECT_UNAVAILABILITY";
    public override string Name => "Respect unavailability";
    public override string ParameterSchema => """{"type":"object","properties":{},"additionalProperties":false}""";
    public override bool DefaultIsHard => true;
    public override string DescriptionHu => "Elérhetetlenség időszakára nem osztható be műszak.";

    public override IReadOnlyList<RosterRuleViolation> Evaluate(
        IReadOnlyList<RosterAssignment> roster, RuleConfiguration rule,
        RosterValidationContext context, ValidationScope? scope) =>
        Select(roster, rule, context, scope)
            .Where(assignment => context.Employees.TryGetValue(assignment.EmployeeId, out var employee) &&
                employee.Unavailable.Any(period => assignment.Date >= period.From && assignment.Date <= period.To))
            .Select(assignment => Violation(rule, Key, assignment.EmployeeId, assignment.Date,
                assignment.ShiftType, $"{assignment.Date:yyyy-MM-dd}: a dolgozó erre a napra elérhetetlenséget jelzett."))
            .ToArray();
}

public sealed class MaximumHoursRule : RuleTypeDefinition
{
    public override string Code => "H6";
    public override string Key => "MAX_HOURS";
    public override string Name => "Maximum weekly or monthly hours";
    public override string ParameterSchema => """{"type":"object","properties":{"period":{"type":"string","enum":["week","month"],"default":"week"},"maxHours":{"type":"number","minimum":0},"contractFactor":{"type":"number","minimum":0,"maximum":5,"default":1}},"additionalProperties":false}""";
    public override bool DefaultIsHard => true;
    public override string DescriptionHu => "A munkaórák nem haladhatják meg a szerződéses heti vagy havi keretet.";

    public override IReadOnlyList<RosterRuleViolation> Evaluate(
        IReadOnlyList<RosterAssignment> roster, RuleConfiguration rule,
        RosterValidationContext context, ValidationScope? scope)
    {
        var parameters = Parameters(rule);
        var period = Text(parameters, "period") ?? "week";
        var factor = Number(parameters, "contractFactor", 1);
        var violations = new List<RosterRuleViolation>();
        foreach (var group in Select(roster, rule, context, scope)
                     .Where(item => context.ShiftTypes.ContainsKey(item.ShiftType))
                     .GroupBy(item => item.EmployeeId))
        {
            if (!context.Employees.TryGetValue(group.Key, out var employee))
                continue;
            var buckets = group.GroupBy(item => period == "month"
                ? (Year: item.Date.Year, Period: item.Date.Month)
                : (Year: System.Globalization.ISOWeek.GetYear(item.Date.ToDateTime(TimeOnly.MinValue)),
                    Period: System.Globalization.ISOWeek.GetWeekOfYear(item.Date.ToDateTime(TimeOnly.MinValue))));
            foreach (var bucket in buckets)
            {
                var actual = bucket.Sum(item => context.ShiftTypes[item.ShiftType].DurationMinutes) / 60m;
                var maximum = parameters.TryGetProperty("maxHours", out _)
                    ? Number(parameters, "maxHours", 0)
                    : employee.ContractHoursPerWeek * (period == "month" ? 52m / 12m : 1m) * factor;
                if (actual > maximum)
                    violations.Add(Violation(rule, Key, group.Key, bucket.Min(item => item.Date), null,
                        $"{bucket.Key}: {actual:0.##} munkaóra szerepel a beosztásban, a maximum {maximum:0.##} óra."));
            }
        }
        return violations;
    }
}

public sealed class MaximumConsecutiveWorkDaysRule : RuleTypeDefinition
{
    public override string Code => "H7";
    public override string Key => "MAX_CONSECUTIVE_WORK_DAYS";
    public override string Name => "Maximum consecutive working days";
    public override string ParameterSchema => """{"type":"object","properties":{"max":{"type":"integer","minimum":1,"maximum":31,"default":6}},"additionalProperties":false}""";
    public override bool DefaultIsHard => true;
    public override string DescriptionHu => "Legfeljebb {max} egymást követő munkanap engedélyezett.";

    public override IReadOnlyList<RosterRuleViolation> Evaluate(
        IReadOnlyList<RosterAssignment> roster, RuleConfiguration rule,
        RosterValidationContext context, ValidationScope? scope) =>
        ConsecutiveDayViolations(roster, rule, context, scope, false, Key);

    internal static IReadOnlyList<RosterRuleViolation> ConsecutiveDayViolations(
        IReadOnlyList<RosterAssignment> roster, RuleConfiguration rule,
        RosterValidationContext context, ValidationScope? scope, bool nightsOnly, string ruleKey)
    {
        var maximum = Integer(Parameters(rule), "max", nightsOnly ? 3 : 6);
        var result = new List<RosterRuleViolation>();
        var assignments = Select(roster, rule, context, scope);
        foreach (var employee in assignments.GroupBy(item => item.EmployeeId))
        {
            var worked = employee.Where(item => !nightsOnly ||
                    context.ShiftTypes.TryGetValue(item.ShiftType, out var shift) && shift.IsNight)
                .Select(item => item.Date).ToHashSet();
            if (worked.Count == 0)
                continue;
            var run = 0;
            DateOnly? violationDate = null;
            var first = Math.Max(context.HorizonStart.DayNumber,
                (scope?.From ?? context.HorizonStart).DayNumber);
            var last = Math.Min(context.HorizonEnd.DayNumber,
                (scope?.To ?? context.HorizonEnd).DayNumber);
            for (var dayNumber = first; dayNumber <= last; dayNumber++)
            {
                var date = DateOnly.FromDayNumber(dayNumber);
                run = worked.Contains(date) ? run + 1 : 0;
                if (run == maximum + 1)
                    violationDate = date;
                if (run > maximum && violationDate is not null)
                {
                    result.Add(Violation(rule, ruleKey, employee.Key, violationDate,
                        nightsOnly ? "N" : null,
                        $"{violationDate:yyyy-MM-dd}: a dolgozó több mint {maximum} egymást követő {(nightsOnly ? "éjszakai műszakot" : "munkanapot")} kapott."));
                    violationDate = null;
                }
            }
        }
        return result;
    }
}

public sealed class MaximumConsecutiveNightsRule : RuleTypeDefinition
{
    public override string Code => "H8";
    public override string Key => "MAX_CONSECUTIVE_NIGHTS";
    public override string Name => "Maximum consecutive night shifts";
    public override string ParameterSchema => """{"type":"object","properties":{"max":{"type":"integer","minimum":1,"maximum":31,"default":3}},"additionalProperties":false}""";
    public override bool DefaultIsHard => true;
    public override string DescriptionHu => "Legfeljebb {max} egymást követő éjszakai műszak engedélyezett.";

    public override IReadOnlyList<RosterRuleViolation> Evaluate(
        IReadOnlyList<RosterAssignment> roster, RuleConfiguration rule,
        RosterValidationContext context, ValidationScope? scope) =>
        MaximumConsecutiveWorkDaysRule.ConsecutiveDayViolations(roster, rule, context, scope, true, Key);
}

public sealed class MinimumDaysOffRule : RuleTypeDefinition
{
    public override string Code => "H9";
    public override string Key => "MIN_DAYS_OFF";
    public override string Name => "Minimum days off in horizon";
    public override string ParameterSchema => """{"type":"object","properties":{"days":{"type":"integer","minimum":0,"maximum":31,"default":0}},"required":["days"],"additionalProperties":false}""";
    public override bool DefaultIsHard => true;
    public override bool IsConfigurable => true;
    public override string DescriptionHu => "A dolgozónak legalább {days} pihenőnapja legyen a horizonton.";

    public override IReadOnlyList<RosterRuleViolation> Evaluate(
        IReadOnlyList<RosterAssignment> roster, RuleConfiguration rule,
        RosterValidationContext context, ValidationScope? scope)
    {
        var minimum = Integer(Parameters(rule), "days", 0);
        var result = new List<RosterRuleViolation>();
        foreach (var employee in context.Employees.Keys)
        {
            var marker = new RosterAssignment(employee, context.HorizonStart, string.Empty);
            if (!IsInScope(marker, rule, context) ||
                scope?.EmployeeId is not null && scope.EmployeeId != employee)
                continue;
            var daysOff = Enumerable.Range(0, context.HorizonEnd.DayNumber - context.HorizonStart.DayNumber + 1)
                .Select(offset => context.HorizonStart.AddDays(offset))
                .Count(date => !roster.Any(item => item.EmployeeId == employee && item.Date == date));
            if (daysOff < minimum)
            {
                var shortfall = minimum - daysOff;
                result.Add(Violation(rule, Key, employee, null, null,
                    $"A dolgozónak {daysOff} pihenőnapja van, az előírt minimum {minimum}.", shortfall));
            }
        }
        return result;
    }
}

public sealed class RequestsRule : RuleTypeDefinition
{
    public override string Code => "S1";
    public override string Key => "REQUESTS";
    public override string Name => "Employee requests";
    public override string ParameterSchema => """{"type":"object","properties":{},"additionalProperties":false}""";
    public override bool DefaultIsHard => false;
    public override string DescriptionHu => "A megsértett dolgozói kérések prioritással súlyozott büntetést kapnak.";

    public override IReadOnlyList<RosterRuleViolation> Evaluate(
        IReadOnlyList<RosterAssignment> roster, RuleConfiguration rule,
        RosterValidationContext context, ValidationScope? scope)
    {
        var result = new List<RosterRuleViolation>();
        foreach (var request in context.Requests)
        {
            if (scope?.EmployeeId is not null && scope.EmployeeId != request.EmployeeId ||
                scope?.From is not null && request.Date < scope.From ||
                scope?.To is not null && request.Date > scope.To ||
                !IsInScope(new RosterAssignment(request.EmployeeId, request.Date, string.Empty), rule, context))
                continue;
            var assigned = roster.FirstOrDefault(item =>
                item.EmployeeId == request.EmployeeId && item.Date == request.Date);
            var violated = request.Type.ToUpperInvariant() switch
            {
                "DAY_OFF" => assigned is not null,
                "SHIFT_PREFERENCE" => assigned is null || request.ShiftType is not null &&
                    !string.Equals(assigned.ShiftType, request.ShiftType, StringComparison.OrdinalIgnoreCase),
                "AVOID_SHIFT_TYPE" => assigned is not null && request.ShiftType is not null &&
                    string.Equals(assigned.ShiftType, request.ShiftType, StringComparison.OrdinalIgnoreCase),
                _ => false
            };
            if (violated)
                result.Add(Violation(rule, Key, request.EmployeeId, request.Date, assigned?.ShiftType,
                    $"{request.Date:yyyy-MM-dd}: nem teljesült a dolgozó {request.Type} kérése.",
                    Math.Max(1, request.Priority)));
        }
        return result;
    }
}

public sealed class WorkloadEvennessRule : RuleTypeDefinition
{
    public override string Code => "S2";
    public override string Key => "WORKLOAD_EVENNESS";
    public override string Name => "Workload evenness";
    public override string ParameterSchema => """{"type":"object","properties":{"toleranceHours":{"type":"number","minimum":0,"default":0}},"additionalProperties":false}""";
    public override bool DefaultIsHard => false;
    public override string DescriptionHu => "Bünteti a szerződéses aránytól való munkaóra-eltérést.";

    public override IReadOnlyList<RosterRuleViolation> Evaluate(
        IReadOnlyList<RosterAssignment> roster, RuleConfiguration rule,
        RosterValidationContext context, ValidationScope? scope)
    {
        var tolerance = Number(Parameters(rule), "toleranceHours", 0);
        var days = Math.Max(0, context.HorizonEnd.DayNumber - context.HorizonStart.DayNumber + 1);
        var result = new List<RosterRuleViolation>();
        foreach (var employee in context.Employees.Values)
        {
            if (scope?.EmployeeId is not null && scope.EmployeeId != employee.Id ||
                !IsInScope(new RosterAssignment(employee.Id, context.HorizonStart, string.Empty), rule, context))
                continue;
            var hours = roster.Where(item => item.EmployeeId == employee.Id &&
                    context.ShiftTypes.ContainsKey(item.ShiftType))
                .Sum(item => context.ShiftTypes[item.ShiftType].DurationMinutes) / 60m;
            var expected = employee.ContractHoursPerWeek * days / 7m;
            var deviation = Math.Max(0, Math.Abs(hours - expected) - tolerance);
            if (deviation > 0)
                result.Add(Violation(rule, Key, employee.Id, null, null,
                    $"A dolgozó terhelése {deviation:0.##} órával tér el a szerződéses aránytól.", deviation));
        }
        return result;
    }
}

public sealed class FairNightDistributionRule : RuleTypeDefinition
{
    public override string Code => "S3";
    public override string Key => "FAIR_NIGHT_DISTRIBUTION";
    public override string Name => "Fair night-shift distribution";
    public override string ParameterSchema => """{"type":"object","properties":{},"additionalProperties":false}""";
    public override bool DefaultIsHard => false;
    public override string DescriptionHu => "A dolgozók éjszakai műszakszámai közötti eltérést bünteti.";

    public override IReadOnlyList<RosterRuleViolation> Evaluate(
        IReadOnlyList<RosterAssignment> roster, RuleConfiguration rule,
        RosterValidationContext context, ValidationScope? scope) =>
        FairDistribution(roster, rule, context, scope, true, Key);

    internal static IReadOnlyList<RosterRuleViolation> FairDistribution(
        IReadOnlyList<RosterAssignment> roster, RuleConfiguration rule,
        RosterValidationContext context, ValidationScope? scope, bool nights, string ruleKey)
    {
        var employees = context.Employees.Keys
            .Where(id => IsInScope(new RosterAssignment(id, context.HorizonStart, string.Empty), rule, context))
            .ToArray();
        if (employees.Length < 2)
            return [];
        var counts = employees.Select(id => roster.Count(item => item.EmployeeId == id &&
            (nights
                ? context.ShiftTypes.TryGetValue(item.ShiftType, out var shift) && shift.IsNight
                : item.Date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday))).ToArray();
        var difference = counts.Max() - counts.Min();
        return difference <= 0 ? [] :
            [Violation(rule, ruleKey, null, null, null,
                $"A dolgozók közötti {(nights ? "éjszakai" : "hétvégi")} műszakeltérés {difference}.",
                difference)];
    }
}

public sealed class FairWeekendDistributionRule : RuleTypeDefinition
{
    public override string Code => "S4";
    public override string Key => "FAIR_WEEKEND_DISTRIBUTION";
    public override string Name => "Fair weekend distribution";
    public override string ParameterSchema => """{"type":"object","properties":{},"additionalProperties":false}""";
    public override bool DefaultIsHard => false;
    public override string DescriptionHu => "A dolgozók hétvégi műszakszámai közötti eltérést bünteti.";

    public override IReadOnlyList<RosterRuleViolation> Evaluate(
        IReadOnlyList<RosterAssignment> roster, RuleConfiguration rule,
        RosterValidationContext context, ValidationScope? scope) =>
        FairNightDistributionRule.FairDistribution(roster, rule, context, scope, false, Key);
}

public sealed class PatternStabilityRule : RuleTypeDefinition
{
    public override string Code => "S5";
    public override string Key => "PATTERN_STABILITY";
    public override string Name => "Shift pattern stability";
    public override string ParameterSchema => """{"type":"object","properties":{},"additionalProperties":false}""";
    public override bool DefaultIsHard => false;
    public override string DescriptionHu => "Bünteti az egymást követő munkanapokon történő műszaktípus-váltásokat.";

    public override IReadOnlyList<RosterRuleViolation> Evaluate(
        IReadOnlyList<RosterAssignment> roster, RuleConfiguration rule,
        RosterValidationContext context, ValidationScope? scope)
    {
        var result = new List<RosterRuleViolation>();
        foreach (var employee in Select(roster, rule, context, scope).GroupBy(item => item.EmployeeId))
        {
            var days = employee.GroupBy(item => item.Date)
                .ToDictionary(group => group.Key, group => group.First().ShiftType);
            foreach (var day in days.Keys.Order())
            {
                var nextDate = day.AddDays(1);
                if (days.TryGetValue(nextDate, out var nextShift) && days[day] != nextShift)
                    result.Add(Violation(rule, Key, employee.Key, nextDate, nextShift,
                        $"{nextDate:yyyy-MM-dd}: a műszaktípus megváltozik az előző munkanaphoz képest."));
            }
        }
        return result;
    }
}

public sealed class OverCoverageRule : RuleTypeDefinition
{
    public override string Code => "S6";
    public override string Key => "OVER_COVERAGE";
    public override string Name => "Minimize over-coverage";
    public override string ParameterSchema => """{"type":"object","properties":{},"additionalProperties":false}""";
    public override bool DefaultIsHard => false;
    public override string DescriptionHu => "Bünteti az igény maximuma feletti műszaklétszámot.";

    public override IReadOnlyList<RosterRuleViolation> Evaluate(
        IReadOnlyList<RosterAssignment> roster, RuleConfiguration rule,
        RosterValidationContext context, ValidationScope? scope)
    {
        var result = new List<RosterRuleViolation>();
        foreach (var demand in context.Demand.Where(item => item.Maximum is not null))
        {
            if (scope?.CoverageCells is not null &&
                !scope.CoverageCells.Contains((demand.Date, demand.ShiftType)))
                continue;
            var assigned = roster.Count(item => item.Date == demand.Date &&
                item.ShiftType == demand.ShiftType &&
                (demand.Skill is null || context.Employees.TryGetValue(item.EmployeeId, out var employee) &&
                 employee.Skills.Contains(demand.Skill)) && IsInScope(item, rule, context));
            var excess = assigned - demand.Maximum!.Value;
            if (excess > 0)
                result.Add(Violation(rule, Key, null, demand.Date, demand.ShiftType,
                    $"{demand.Date:yyyy-MM-dd}: {demand.ShiftType} műszakban {excess} fővel több a beosztás az igény maximumánál.",
                    excess));
        }
        return result;
    }
}

public sealed class PreviousVersionDeviationRule : RuleTypeDefinition
{
    public override string Code => "S7";
    public override string Key => "PREVIOUS_PUBLISHED_DEVIATION";
    public override string Name => "Deviation from previous published roster";
    public override string ParameterSchema => """{"type":"object","properties":{},"additionalProperties":false}""";
    public override bool DefaultIsHard => false;
    // S7 only makes sense as an explicit policy choice and requires a previous
    // PUBLISHED baseline, so it is not injected as an implicit default rule.
    public override bool IsActiveByDefault => false;
    public override string DescriptionHu => "Bünteti a korábbi publikált verziótól eltérő hozzárendeléseket.";

    public override IReadOnlyList<RosterRuleViolation> Evaluate(
        IReadOnlyList<RosterAssignment> roster, RuleConfiguration rule,
        RosterValidationContext context, ValidationScope? scope)
    {
        // Without an earlier published version there is no baseline to deviate
        // from, so a draft-only horizon must not receive S7 penalties.
        if (!context.HasPreviousPublishedRoster && context.PreviousPublishedRoster.Count == 0)
        {
            return [];
        }

        var previous = context.PreviousPublishedRoster
            .GroupBy(item => (item.EmployeeId, item.Date))
            .ToDictionary(group => group.Key, group => group.First().ShiftType);
        var current = roster
            .GroupBy(item => (item.EmployeeId, item.Date))
            .ToDictionary(group => group.Key, group => group.First().ShiftType);
        var changed = previous.Keys.Union(current.Keys)
            .Where(key => previous.GetValueOrDefault(key) != current.GetValueOrDefault(key))
            .Where(key => IsInScope(new RosterAssignment(key.EmployeeId, key.Date,
                current.GetValueOrDefault(key) ?? previous.GetValueOrDefault(key) ?? string.Empty), rule, context))
            .Where(key => scope?.EmployeeId is null || key.EmployeeId == scope.EmployeeId)
            .Where(key => scope?.From is null || key.Date >= scope.From)
            .Where(key => scope?.To is null || key.Date <= scope.To);
        return changed.Select(key => Violation(rule, Key, key.EmployeeId, key.Date,
            current.GetValueOrDefault(key), $"{key.Date:yyyy-MM-dd}: a hozzárendelés eltér a korábbi publikált verziótól."))
            .ToArray();
    }
}
