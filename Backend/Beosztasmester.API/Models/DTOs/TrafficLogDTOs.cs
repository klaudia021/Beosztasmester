using System.Text.Json;

namespace Beosztasmester.Models.DTOs;

/// <summary>Contains one browser-observed API request and its response.</summary>
public sealed record FrontendTrafficLogRequestDto
{
    public required DateTimeOffset Timestamp { get; init; }
    public required string Method { get; init; }
    public required string Url { get; init; }
    public required Dictionary<string, string[]> Query { get; init; }
    public JsonElement? RequestBody { get; init; }
    public int? ResponseStatus { get; init; }
    public JsonElement? ResponseBody { get; init; }
    public string? Error { get; init; }
}

/// <summary>Represents a completed API transaction written to a local traffic log.</summary>
public sealed record TrafficLogRecord(
    string Source,
    DateTimeOffset Timestamp,
    string Method,
    string Url,
    IReadOnlyDictionary<string, string[]> Query,
    JsonElement? RequestBody,
    int? ResponseStatus,
    JsonElement? ResponseBody,
    string? Error);
