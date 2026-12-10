namespace Beosztasmester.Services.RuleCatalog;

public sealed record RuleTypeCatalogItem(
    string Code,
    string Key,
    string Name,
    System.Text.Json.JsonElement ParamsSchema,
    string DefaultSeverity,
    bool DefaultIsHard,
    bool Configurable,
    string Description,
    string DescriptionEn);

public sealed class RuleTypeRegistry
{
    private readonly IReadOnlyList<IRuleTypeDefinition> _definitions;
    private readonly IReadOnlyDictionary<string, IRuleTypeDefinition> _byCode;

    public RuleTypeRegistry(IEnumerable<IRuleTypeDefinition> definitions)
    {
        _definitions = definitions.ToArray();
        _byCode = _definitions.SelectMany(definition => new[]
            {
                (Code: definition.Code, Definition: definition),
                (Code: definition.Key, Definition: definition)
            })
            .ToDictionary(item => item.Code, item => item.Definition, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<IRuleTypeDefinition> Definitions => _definitions;

    public IRuleTypeDefinition? Find(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return null;

        if (_byCode.TryGetValue(code, out var definition))
            return definition;

        var legacyNightSuffix = "MAX_CONSECUTIVE_NIGHTS_";
        if (code.StartsWith(legacyNightSuffix, StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(code.AsSpan(legacyNightSuffix.Length), out _))
            return _byCode["MAX_CONSECUTIVE_NIGHTS"];
        return null;
    }

    public IReadOnlyList<RuleTypeCatalogItem> GetCatalog() =>
        _definitions.Select(definition =>
        {
            using var document = System.Text.Json.JsonDocument.Parse(definition.ParameterSchema);
            return new RuleTypeCatalogItem(
                definition.Code,
                definition.Key,
                definition.Name,
                document.RootElement.Clone(),
                definition.DefaultIsHard ? "HARD" : "SOFT",
                definition.DefaultIsHard,
                definition.IsConfigurable,
                definition.DescriptionHu,
                definition.DescriptionEn);
        }).ToArray();
}
