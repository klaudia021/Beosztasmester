using Beosztasmester.Models.DTOs;
using Microsoft.AspNetCore.WebUtilities;

namespace Beosztasmester.Services;

public sealed class SolverTrafficLoggingHandler(
    TrafficLogWriter trafficLogWriter,
    ILogger<SolverTrafficLoggingHandler> logger) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var requestBody = request.Content is null
            ? null
            : await request.Content.ReadAsStringAsync(cancellationToken);

        HttpResponseMessage response;
        try
        {
            response = await base.SendAsync(request, cancellationToken);
        }
        catch (Exception exception) when (
            exception is HttpRequestException or TaskCanceledException)
        {
            await TryAppendAsync(CreateRecord(request, requestBody, null, null, exception.Message));
            throw;
        }

        var responseBody = response.Content is null
            ? null
            : await response.Content.ReadAsStringAsync(cancellationToken);
        await TryAppendAsync(CreateRecord(
            request,
            requestBody,
            (int)response.StatusCode,
            responseBody,
            null));

        return response;
    }

    private static TrafficLogRecord CreateRecord(
        HttpRequestMessage request,
        string? requestBody,
        int? responseStatus,
        string? responseBody,
        string? error)
    {
        var uri = request.RequestUri;
        var query = uri is null
            ? new Dictionary<string, string[]>()
            : QueryHelpers.ParseQuery(uri.Query)
                .ToDictionary(
                    item => item.Key,
                    item => item.Value.Select(value => value ?? string.Empty).ToArray());

        return new TrafficLogRecord(
            Source: "solver",
            Timestamp: DateTimeOffset.Now,
            Method: request.Method.Method,
            Url: uri?.ToString() ?? string.Empty,
            Query: query,
            RequestBody: TrafficLogWriter.ParseBody(requestBody),
            ResponseStatus: responseStatus,
            ResponseBody: TrafficLogWriter.ParseBody(responseBody),
            Error: error);
    }

    private async Task TryAppendAsync(TrafficLogRecord record)
    {
        try
        {
            await trafficLogWriter.AppendBackendAsync(record, CancellationToken.None);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            logger.LogError(exception, "Could not append solver traffic to the back-end log.");
        }
    }
}
