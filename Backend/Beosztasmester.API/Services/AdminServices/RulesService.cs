using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Beosztasmester.Models;
using Beosztasmester.Models.Data;
using Beosztasmester.Models.DTOs;
using Beosztasmester.Services.RuleCatalog;

namespace Beosztasmester.Services;

public interface IRulesService
{
    Task<IEnumerable<RuleDto>> GetRulesAsync(Guid departmentId, bool? isActiveOnly);
    Task<RuleDto?> GetRuleByIdAsync(Guid id);
    Task<RuleDto> CreateRuleAsync(CreateRuleDto dto);
    Task<bool> UpdateRuleAsync(Guid id, CreateRuleDto dto);
    Task<bool> ToggleRuleStatusAsync(Guid id, bool isActive);
    Task<bool> DeleteRuleAsync(Guid id);

    // F10: Természetes nyelvű szabály feldolgozása (AI / Mocked LLM)
    Task<ParseRuleResponseDto> ParseNaturalLanguageRuleAsync(ParseRuleRequestDto dto);
}
public class RulesService : IRulesService
{
    private readonly DataContext _dataContext;
    private readonly RuleTypeRegistry _ruleTypes;

    public RulesService(DataContext c, RuleTypeRegistry ruleTypes)
    {
        _dataContext = c;
        _ruleTypes = ruleTypes;
    }
    public async Task<IEnumerable<RuleDto>> GetRulesAsync(Guid departmentId, bool? isActiveOnly)
    {
        await EnsureCatalogRulesExistAsync(departmentId);

        var query = _dataContext.Rules.Where(r => r.DepartmentId == departmentId);

        if (isActiveOnly.HasValue && isActiveOnly.Value)
        {
            query = query.Where(r => r.IsActive);
        }

        var rules = await query.ToListAsync();
        return rules
            .OrderBy(rule => _ruleTypes.Find(rule.TypeCode)?.Code ?? rule.TypeCode)
            .ThenBy(rule => rule.Scope)
            .Select(ToDto)
            .ToList();
    }

    /// <summary>
    /// The Rules page must list every registered rule type, not only rows that were
    /// explicitly created. Missing catalog types are materialized with catalog
    /// defaults so they can be viewed, edited and toggled like any other rule.
    /// </summary>
    private async Task EnsureCatalogRulesExistAsync(Guid departmentId)
    {
        var existing = await _dataContext.Rules
            .Where(rule => rule.DepartmentId == departmentId)
            .ToListAsync();
        var existingKeys = existing
            .Select(rule => _ruleTypes.Find(rule.TypeCode)?.Key)
            .Where(key => key is not null)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var missing = _ruleTypes.Definitions
            .Where(definition => !existingKeys.Contains(definition.Key))
            .ToList();
        if (missing.Count == 0) return;

        foreach (var definition in missing)
        {
            _dataContext.Rules.Add(new Rule
            {
                DepartmentId = departmentId,
                TypeCode = definition.Key,
                Scope = "Global",
                ScopeRefId = null,
                IsHard = definition.DefaultIsHard,
                Weight = definition.DefaultIsHard ? 0 : 1,
                ParametersJson = DefaultParametersJson(definition),
                IsActive = definition.IsActiveByDefault
            });
        }

        await _dataContext.SaveChangesAsync();
    }

    private static string DefaultParametersJson(IRuleTypeDefinition definition)
    {
        using var schema = JsonDocument.Parse(definition.ParameterSchema);
        var defaults = new Dictionary<string, JsonElement>();
        if (schema.RootElement.TryGetProperty("properties", out var properties))
        {
            foreach (var property in properties.EnumerateObject())
            {
                if (property.Value.TryGetProperty("default", out var defaultValue))
                {
                    defaults[property.Name] = defaultValue.Clone();
                }
            }
        }

        return defaults.Count == 0 ? "{}" : JsonSerializer.Serialize(defaults);
    }

    private static RuleDto ToDto(Rule rule) => new()
    {
        Id = rule.Id,
        DepartmentId = rule.DepartmentId,
        TypeCode = rule.TypeCode,
        Scope = rule.Scope,
        ScopeRefId = rule.ScopeRefId,
        IsHard = rule.IsHard,
        Weight = rule.Weight,
        ParametersJson = rule.ParametersJson,
        IsActive = rule.IsActive
    };

    public async Task<RuleDto?> GetRuleByIdAsync(Guid id)
    {
        var rule = await _dataContext.Rules.FirstOrDefaultAsync(item => item.Id == id);
        if (rule == null) return null;

        return new RuleDto
        {
            Id = rule.Id,
            DepartmentId = rule.DepartmentId,
            TypeCode = rule.TypeCode,
            Scope = rule.Scope,
            ScopeRefId = rule.ScopeRefId,
            IsHard = rule.IsHard,
            Weight = rule.Weight,
            ParametersJson = rule.ParametersJson,
            IsActive = rule.IsActive
        };
    }

    public async Task<RuleDto> CreateRuleAsync(CreateRuleDto dto)
    {
        var type = ValidateRule(dto);

        var rule = new Rule
        {
            DepartmentId = dto.DepartmentId,
            TypeCode = type.Key,
            Scope = CanonicalScope(dto.Scope),
            ScopeRefId = dto.ScopeRefId,
            IsHard = dto.IsHard,
            Weight = dto.Weight,
            ParametersJson = dto.ParametersJson,
            IsActive = true
        };

        _dataContext.Rules.Add(rule);
        await _dataContext.SaveChangesAsync();

        return new RuleDto
        {
            Id = rule.Id,
            DepartmentId = rule.DepartmentId,
            TypeCode = rule.TypeCode,
            Scope = rule.Scope,
            ScopeRefId = rule.ScopeRefId,
            IsHard = rule.IsHard,
            Weight = rule.Weight,
            ParametersJson = rule.ParametersJson,
            IsActive = rule.IsActive
        };
    }

    public async Task<bool> UpdateRuleAsync(Guid id, CreateRuleDto dto)
    {
        var rule = await _dataContext.Rules.FirstOrDefaultAsync(item => item.Id == id);
        if (rule == null) return false;

        var type = ValidateRule(dto);

        rule.TypeCode = type.Key;
        rule.Scope = CanonicalScope(dto.Scope);
        rule.ScopeRefId = dto.ScopeRefId;
        rule.IsHard = dto.IsHard;
        rule.Weight = dto.Weight;
        rule.ParametersJson = dto.ParametersJson;

        await _dataContext.SaveChangesAsync();
        return true;
    }

    public async Task<bool> ToggleRuleStatusAsync(Guid id, bool isActive)
    {
        var rule = await _dataContext.Rules.FirstOrDefaultAsync(item => item.Id == id);
        if (rule == null) return false;

        rule.IsActive = isActive;
        await _dataContext.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteRuleAsync(Guid id)
    {
        var rule = await _dataContext.Rules.FirstOrDefaultAsync(item => item.Id == id);
        if (rule == null) return false;

        rule.DeletedAtUtc = DateTime.UtcNow;
        await _dataContext.SaveChangesAsync();
        return true;
    }

    /// <summary>
    /// F10: Szabadszöveges szabály értelmezése (NL Parsing).
    /// </summary>
    public async Task<ParseRuleResponseDto> ParseNaturalLanguageRuleAsync(ParseRuleRequestDto dto)
    {
        var text = dto.NaturalText.ToLower().Trim();

        // Példa kétértelműségi vizsgálatra (Specifikáció elvárás!)
        if (text.Contains("szerdánként nem dolgozhat") && !text.Contains("kovács") && !text.Contains("péter"))
        {
            return new ParseRuleResponseDto
            {
                NeedsClarification = true,
                ClarificationQuestion = "Melyik dolgozóra vonatkozik a szabály? Kérlek add meg a nevét!",
                HumanReadableDescription = "Hiányos kifejezés",
                ExtractedRule = null
            };
        }

        // Példa minta-felismerésre (Ezt később lecserélheted OpenAI / LLM API hívásra)
        if (text.Contains("éjszakai") && text.Contains("legfeljebb"))
        {
            return new ParseRuleResponseDto
            {
                NeedsClarification = false,
                HumanReadableDescription = "Egymást követő éjszakai műszakok maximális száma: 3 nap (Kemény korlátozás)",
                ExtractedRule = new CreateRuleDto
                {
                    DepartmentId = dto.DepartmentId,
                    TypeCode = "MAX_CONSECUTIVE_NIGHTS",
                    Scope = "Global",
                    IsHard = true,
                    Weight = 0,
                    ParametersJson = JsonSerializer.Serialize(new { max = 3 })
                }
            };
        }

        // Fallback / Alapértelmezett értelmezés
        return new ParseRuleResponseDto
        {
            NeedsClarification = false,
            HumanReadableDescription = $"Értelmezett szabály: {dto.NaturalText}",
            ExtractedRule = new CreateRuleDto
            {
                DepartmentId = dto.DepartmentId,
                TypeCode = "CUSTOM_RULE",
                Scope = "Global",
                IsHard = false,
                Weight = 5,
                ParametersJson = "{}"
            }
        };
    }

    private IRuleTypeDefinition ValidateRule(CreateRuleDto dto)
    {
        var errors = new List<RuleFieldError>();
        if (dto.DepartmentId == Guid.Empty)
            errors.Add(new RuleFieldError("departmentId", "A szervezeti egység megadása kötelező."));
        var definition = _ruleTypes.Find(dto.TypeCode);
        if (definition is null)
            errors.Add(new RuleFieldError("typeCode", "Ismeretlen szabálytípus."));
        else
        {
            errors.AddRange(RuleParameterValidator.Validate(definition, dto.ParametersJson));
            if (!definition.IsConfigurable && dto.IsHard != definition.DefaultIsHard)
                errors.Add(new RuleFieldError("isHard", "Ennek a szabálytípusnak a besorolása nem módosítható."));
        }

        var scope = NormalizeScope(dto.Scope);
        if (!new[] { "global", "orgunit", "department", "employeegroup", "employee" }.Contains(scope))
            errors.Add(new RuleFieldError("scope", "A scope értéke Global, OrgUnit, EmployeeGroup vagy Employee lehet."));
        else if (scope != "global" && (dto.ScopeRefId is null || dto.ScopeRefId == Guid.Empty))
            errors.Add(new RuleFieldError("scopeRefId", "A kiválasztott scope-hoz célazonosító szükséges."));
        if (dto.Weight < 0)
            errors.Add(new RuleFieldError("weight", "A súly nem lehet negatív."));

        if (errors.Count > 0)
            throw new RuleInputValidationException(errors);
        return definition!;
    }

    private static string NormalizeScope(string? scope) =>
        string.Concat(scope?.Where(char.IsLetterOrDigit) ?? []).ToLowerInvariant();

    private static string CanonicalScope(string scope) =>
        NormalizeScope(scope) switch
        {
            "global" => "Global",
            "orgunit" or "department" => "OrgUnit",
            "employeegroup" => "EmployeeGroup",
            "employee" => "Employee",
            _ => scope
        };
}

public sealed class RuleInputValidationException(IReadOnlyList<RuleFieldError> errors)
    : Exception("The rule input is invalid.")
{
    public IReadOnlyList<RuleFieldError> Errors { get; } = errors;
}
