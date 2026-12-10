using System.Text.Json;
using Beosztasmester.Models.DTOs;

namespace Beosztasmester.Services.RuleCatalog;

public static class RuleParameterValidator
{
    public static IReadOnlyList<RuleFieldError> Validate(
        IRuleTypeDefinition definition,
        string? parametersJson)
    {
        if (string.IsNullOrWhiteSpace(parametersJson))
            return [new RuleFieldError("parameters", "A paraméterek megadása kötelező.")];

        JsonDocument parameters;
        try
        {
            parameters = JsonDocument.Parse(parametersJson);
        }
        catch (JsonException)
        {
            return [new RuleFieldError("parameters", "A paramétereknek érvényes JSON objektumnak kell lenniük.")];
        }

        using (parameters)
        using (var schema = JsonDocument.Parse(definition.ParameterSchema))
        {
            if (parameters.RootElement.ValueKind != JsonValueKind.Object)
                return [new RuleFieldError("parameters", "A paramétereknek JSON objektumnak kell lenniük.")];

            var errors = new List<RuleFieldError>();
            var properties = schema.RootElement.GetProperty("properties");
            var required = schema.RootElement.TryGetProperty("required", out var requiredItems)
                ? requiredItems.EnumerateArray().Select(value => value.GetString()!).ToHashSet(StringComparer.Ordinal)
                : [];

            foreach (var name in required)
                if (!parameters.RootElement.TryGetProperty(name, out _))
                    errors.Add(new RuleFieldError($"parameters.{name}", "Ez a mező kötelező."));

            foreach (var property in parameters.RootElement.EnumerateObject())
            {
                if (!properties.TryGetProperty(property.Name, out var propertySchema))
                {
                    if (schema.RootElement.TryGetProperty("additionalProperties", out var additional) &&
                        additional.ValueKind == JsonValueKind.False)
                        errors.Add(new RuleFieldError($"parameters.{property.Name}", "Ismeretlen paraméter."));
                    continue;
                }

                var type = propertySchema.GetProperty("type").GetString();
                var validType = type switch
                {
                    "integer" => property.Value.ValueKind == JsonValueKind.Number &&
                                 property.Value.TryGetInt64(out _),
                    "number" => property.Value.ValueKind == JsonValueKind.Number &&
                                property.Value.TryGetDecimal(out _),
                    "boolean" => property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                    "string" => property.Value.ValueKind == JsonValueKind.String,
                    "array" => property.Value.ValueKind == JsonValueKind.Array,
                    _ => false
                };
                if (!validType)
                {
                    errors.Add(new RuleFieldError($"parameters.{property.Name}", $"A mező típusa {type} kell legyen."));
                    continue;
                }

                if (propertySchema.TryGetProperty("minimum", out var minimum) &&
                    property.Value.TryGetDecimal(out var number) && number < minimum.GetDecimal())
                    errors.Add(new RuleFieldError($"parameters.{property.Name}", $"Az érték legalább {minimum.GetDecimal()} kell legyen."));
                if (propertySchema.TryGetProperty("maximum", out var maximum) &&
                    property.Value.TryGetDecimal(out number) && number > maximum.GetDecimal())
                    errors.Add(new RuleFieldError($"parameters.{property.Name}", $"Az érték legfeljebb {maximum.GetDecimal()} lehet."));
                if (propertySchema.TryGetProperty("enum", out var enumValues) &&
                    !enumValues.EnumerateArray().Any(option =>
                        option.ValueKind == property.Value.ValueKind &&
                        option.ToString() == property.Value.ToString()))
                    errors.Add(new RuleFieldError($"parameters.{property.Name}", "Az érték nem szerepel az engedélyezett lehetőségek között."));
            }

            return errors;
        }
    }
}
