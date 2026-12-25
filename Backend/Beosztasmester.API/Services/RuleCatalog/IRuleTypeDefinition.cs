using System.Text.Json;
using Beosztasmester.Models.Validation;

namespace Beosztasmester.Services.RuleCatalog;

public interface IRuleTypeDefinition
{
    string Code { get; }
    string Key { get; }
    string Name { get; }
    string ParameterSchema { get; }
    bool DefaultIsHard { get; }
    bool IsConfigurable { get; }
    bool IsActiveByDefault { get; }
    string DescriptionHu { get; }
    string DescriptionEn { get; }
    int MaxHorizonDays { get; }
    IReadOnlyList<RosterRuleViolation> Evaluate(
        IReadOnlyList<RosterAssignment> roster,
        RuleConfiguration rule,
        RosterValidationContext context,
        ValidationScope? scope);
}

public abstract class RuleTypeDefinition : IRuleTypeDefinition
{
    public abstract string Code { get; }
    public abstract string Key { get; }
    public abstract string Name { get; }
    public abstract string ParameterSchema { get; }
    public abstract bool DefaultIsHard { get; }
    public virtual bool IsConfigurable => false;
    public virtual bool IsActiveByDefault => true;
    public abstract string DescriptionHu { get; }
    public virtual string DescriptionEn => Name;
    public virtual int MaxHorizonDays => 31;

    public abstract IReadOnlyList<RosterRuleViolation> Evaluate(
        IReadOnlyList<RosterAssignment> roster,
        RuleConfiguration rule,
        RosterValidationContext context,
        ValidationScope? scope);

    protected static JsonElement Parameters(RuleConfiguration rule)
    {
        using var document = JsonDocument.Parse(rule.ParametersJson);
        return document.RootElement.Clone();
    }

    protected static int Integer(JsonElement parameters, string name, int fallback) =>
        parameters.TryGetProperty(name, out var value) && value.TryGetInt32(out var result)
            ? result
            : fallback;

    protected static decimal Number(JsonElement parameters, string name, decimal fallback) =>
        parameters.TryGetProperty(name, out var value) && value.TryGetDecimal(out var result)
            ? result
            : fallback;

    protected static string? Text(JsonElement parameters, string name) =>
        parameters.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    protected static bool IsInScope(
        RosterAssignment assignment,
        RuleConfiguration rule,
        RosterValidationContext context)
    {
        return rule.Scope.ToLowerInvariant() switch
        {
            "global" => true,
            "orgunit" or "department" => string.Equals(
                rule.ScopeRefId ?? context.OrgUnitId, context.OrgUnitId, StringComparison.OrdinalIgnoreCase),
            "employee" => string.Equals(rule.ScopeRefId, assignment.EmployeeId, StringComparison.OrdinalIgnoreCase),
            "employeegroup" => rule.ScopeRefId is not null &&
                context.EmployeeGroups.TryGetValue(rule.ScopeRefId, out var group) &&
                group.Contains(assignment.EmployeeId),
            _ => false
        };
    }

    protected static bool IsInWindow(RosterAssignment assignment, ValidationScope? scope) =>
        scope is null ||
        (scope.EmployeeId is null || assignment.EmployeeId == scope.EmployeeId) &&
        (scope.From is null || assignment.Date >= scope.From) &&
        (scope.To is null || assignment.Date <= scope.To);

    protected static string Severity(RuleConfiguration rule) => rule.IsHard ? "HARD" : "SOFT";

    protected static RosterRuleViolation Violation(
        RuleConfiguration rule,
        string key,
        string? employeeId,
        DateOnly? date,
        string? shift,
        string message,
        decimal basePenalty = 1) =>
        new(string.IsNullOrEmpty(rule.RuleCode) ? rule.Type : rule.RuleCode,
            key, Severity(rule), employeeId, date, shift, message,
            rule.IsHard ? 0 : basePenalty * Math.Max(0, rule.Weight));

    protected static DateTimeOffset ShiftStart(
        RosterAssignment assignment,
        RosterValidationContext context)
    {
        var shift = context.ShiftTypes[assignment.ShiftType];
        var local = assignment.Date.ToDateTime(shift.Start, DateTimeKind.Unspecified);
        var offset = context.TimeZone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    protected static DateTimeOffset ShiftEnd(
        RosterAssignment assignment,
        RosterValidationContext context)
    {
        var shift = context.ShiftTypes[assignment.ShiftType];
        return ShiftStart(assignment, context).AddMinutes(shift.DurationMinutes);
    }

    protected static IReadOnlyList<RosterAssignment> Select(
        IReadOnlyList<RosterAssignment> roster,
        RuleConfiguration rule,
        RosterValidationContext context,
        ValidationScope? scope) =>
        roster.Where(item => IsInScope(item, rule, context) && IsInWindow(item, scope)).ToArray();
}
