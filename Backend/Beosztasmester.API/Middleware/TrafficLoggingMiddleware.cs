using System.Text;
using Beosztasmester.Models.DTOs;
using Beosztasmester.Services;

namespace Beosztasmester.Middleware;

public sealed class TrafficLoggingMiddleware(
    RequestDelegate next,
    ILogger<TrafficLoggingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, TrafficLogWriter trafficLogWriter)
    {
        if (!context.Request.Path.StartsWithSegments("/api"))
        {
            await next(context);
            return;
        }

        context.Request.EnableBuffering();
        var requestBody = await ReadBodyAsync(context.Request.Body, context.RequestAborted);
        if (context.Request.Body.CanSeek)
        {
            context.Request.Body.Position = 0;
        }

        var originalResponseBody = context.Response.Body;
        await using var responseBuffer = new MemoryStream();
        context.Response.Body = responseBuffer;

        try
        {
            await next(context);
        }
        finally
        {
            context.Response.Body = originalResponseBody;
            var responseBody = Encoding.UTF8.GetString(responseBuffer.ToArray());
            var record = new TrafficLogRecord(
                Source: "front-end",
                Timestamp: DateTimeOffset.Now,
                Method: context.Request.Method,
                Url: $"{context.Request.Path}{context.Request.QueryString}",
                Query: context.Request.Query.ToDictionary(
                    item => item.Key,
                    item => item.Value.Select(value => value ?? string.Empty).ToArray()),
                RequestBody: TrafficLogWriter.ParseBody(requestBody),
                ResponseStatus: context.Response.StatusCode,
                ResponseBody: TrafficLogWriter.ParseBody(responseBody),
                Error: null);

            try
            {
                await trafficLogWriter.AppendBackendAsync(record, CancellationToken.None);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException)
            {
                logger.LogError(exception, "Could not append API traffic to the back-end log.");
            }

            responseBuffer.Position = 0;
            await responseBuffer.CopyToAsync(originalResponseBody, CancellationToken.None);
        }
    }

    private static async Task<string?> ReadBodyAsync(Stream body, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(
            body,
            Encoding.UTF8,
            detectEncodingFromByteOrderMarks: true,
            leaveOpen: true);
        var content = await reader.ReadToEndAsync(cancellationToken);
        return content.Length == 0 ? null : content;
    }
}
