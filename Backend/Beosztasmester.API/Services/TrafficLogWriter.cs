using System.Globalization;
using System.Text;
using System.Text.Json;
using Beosztasmester.Models.DTOs;

namespace Beosztasmester.Services;

public sealed class TrafficLogWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _trafficDirectory;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public TrafficLogWriter(IWebHostEnvironment environment, IConfiguration configuration)
    {
        var directory = configuration["TrafficLogging:Directory"] ?? "../../Logs/Traffic";
        _trafficDirectory = Path.GetFullPath(directory, environment.ContentRootPath);
    }

    public Task AppendFrontendAsync(TrafficLogRecord record, CancellationToken cancellationToken) =>
        AppendAsync("front-end", record, cancellationToken);

    public Task AppendBackendAsync(TrafficLogRecord record, CancellationToken cancellationToken) =>
        AppendAsync("back-end", record, cancellationToken);

    public static JsonElement? ParseBody(string? body)
    {
        if (string.IsNullOrEmpty(body))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return JsonSerializer.SerializeToElement(body);
        }
    }

    private async Task AppendAsync(
        string folder,
        TrafficLogRecord record,
        CancellationToken cancellationToken)
    {
        var directory = Path.Combine(_trafficDirectory, folder);
        Directory.CreateDirectory(directory);

        var fileName = $"{DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.log";
        var path = Path.Combine(directory, fileName);
        var line = JsonSerializer.Serialize(record, JsonOptions) + Environment.NewLine;

        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await File.AppendAllTextAsync(path, line, Encoding.UTF8, cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }
}
