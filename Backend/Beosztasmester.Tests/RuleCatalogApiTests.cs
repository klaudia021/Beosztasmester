using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Beosztasmester.Tests;

public sealed class RuleCatalogApiTests
{
    [Fact]
    public async Task CatalogExposesSolverKeysAndParameterSchemas()
    {
        await using var factory = new RosterApiFactory();
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/api/rule-types");
        response.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        var items = body.RootElement.EnumerateArray().ToArray();
        Assert.Equal(16, items.Length);
        Assert.Contains(items, item =>
            item.GetProperty("code").GetString() == "H3" &&
            item.GetProperty("key").GetString() == "MIN_REST_HOURS" &&
            item.GetProperty("defaultSeverity").GetString() == "HARD" &&
            item.GetProperty("paramsSchema").GetProperty("properties").TryGetProperty("hours", out _));
        Assert.Contains(items, item =>
            item.GetProperty("code").GetString() == "S3" &&
            item.GetProperty("key").GetString() == "FAIR_NIGHT_DISTRIBUTION");
    }

    [Fact]
    public async Task RulesListIncludesEveryCatalogRuleTypeWithDefaults()
    {
        await using var factory = new RosterApiFactory();
        using var client = factory.CreateClient();
        var departmentId = Guid.NewGuid();

        using var response = await client.GetAsync($"/api/rules?departmentId={departmentId}");
        response.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var rules = body.RootElement.EnumerateArray().ToArray();

        Assert.Equal(16, rules.Length);
        Assert.Contains(rules, rule =>
            rule.GetProperty("typeCode").GetString() == "PATTERN_STABILITY" &&
            rule.GetProperty("isActive").GetBoolean() &&
            !rule.GetProperty("isHard").GetBoolean() &&
            rule.GetProperty("weight").GetInt32() == 1);
        Assert.Contains(rules, rule =>
            rule.GetProperty("typeCode").GetString() == "PREVIOUS_PUBLISHED_DEVIATION" &&
            !rule.GetProperty("isActive").GetBoolean() &&
            !rule.GetProperty("isHard").GetBoolean());
        Assert.Contains(rules, rule =>
            rule.GetProperty("typeCode").GetString() == "MIN_REST_HOURS" &&
            rule.GetProperty("parametersJson").GetString()!.Contains("\"hours\":11"));

        using var repeat = await client.GetAsync($"/api/rules?departmentId={departmentId}");
        repeat.EnsureSuccessStatusCode();
        using var repeatBody = JsonDocument.Parse(await repeat.Content.ReadAsStringAsync());
        Assert.Equal(16, repeatBody.RootElement.EnumerateArray().Count());

        using var activeOnly = await client.GetAsync(
            $"/api/rules?departmentId={departmentId}&isActiveOnly=true");
        activeOnly.EnsureSuccessStatusCode();
        using var activeBody = JsonDocument.Parse(await activeOnly.Content.ReadAsStringAsync());
        var activeRules = activeBody.RootElement.EnumerateArray().ToArray();
        Assert.DoesNotContain(activeRules, rule =>
            rule.GetProperty("typeCode").GetString() == "PREVIOUS_PUBLISHED_DEVIATION");
        Assert.Contains(activeRules, rule =>
            rule.GetProperty("typeCode").GetString() == "PATTERN_STABILITY");
    }

    [Fact]
    public async Task CreateRuleReturnsFieldErrorsForInvalidParameters()
    {
        await using var factory = new RosterApiFactory();
        using var client = factory.CreateClient();
        var payload = new
        {
            departmentId = Guid.NewGuid(),
            typeCode = "MIN_REST_HOURS",
            scope = "Global",
            scopeRefId = (Guid?)null,
            isHard = true,
            weight = 0,
            parametersJson = """{"hours":99}"""
        };

        using var response = await client.PostAsJsonAsync("/api/rules", payload);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(body.RootElement.GetProperty("errors").EnumerateArray(),
            item => item.GetProperty("field").GetString() == "parameters.hours");
    }

    [Fact]
    public async Task CreateRuleAcceptsParametersMatchingTheRegisteredSchema()
    {
        await using var factory = new RosterApiFactory();
        using var client = factory.CreateClient();
        var payload = new
        {
            departmentId = Guid.NewGuid(),
            typeCode = "MIN_REST_HOURS",
            scope = "Global",
            scopeRefId = (Guid?)null,
            isHard = true,
            weight = 0,
            parametersJson = """{"hours":11}"""
        };

        using var response = await client.PostAsJsonAsync("/api/rules", payload);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task UpdateRuleReturnsFieldErrorsForInvalidParameters()
    {
        await using var factory = new RosterApiFactory();
        using var client = factory.CreateClient();
        var payload = new
        {
            departmentId = Guid.NewGuid(),
            typeCode = "MIN_REST_HOURS",
            scope = "Global",
            scopeRefId = (Guid?)null,
            isHard = true,
            weight = 0,
            parametersJson = """{"hours":11}"""
        };
        using var created = await client.PostAsJsonAsync("/api/rules", payload);
        created.EnsureSuccessStatusCode();
        using var createdBody = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var id = createdBody.RootElement.GetProperty("id").GetGuid();
        var invalidPayload = new
        {
            payload.departmentId,
            payload.typeCode,
            payload.scope,
            payload.scopeRefId,
            payload.isHard,
            payload.weight,
            parametersJson = """{"hours":-1}"""
        };

        using var response = await client.PutAsJsonAsync($"/api/rules/{id}", invalidPayload);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(body.RootElement.GetProperty("errors").EnumerateArray(),
            item => item.GetProperty("field").GetString() == "parameters.hours");
    }
}
