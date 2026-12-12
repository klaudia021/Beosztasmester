using Beosztasmester.Models.DTOs;
using Beosztasmester.Services;
using Microsoft.AspNetCore.Mvc;

namespace Beosztasmester.Controllers.Logging;

[ApiController]
[Route("api/traffic-logs")]
public sealed class TrafficLogsController(TrafficLogWriter trafficLogWriter) : ControllerBase
{
    [HttpPost("frontend")]
    public async Task<IActionResult> WriteFrontendLog(
        [FromBody] FrontendTrafficLogRequestDto entry,
        CancellationToken cancellationToken)
    {
        var record = new TrafficLogRecord(
            Source: "front-end",
            Timestamp: entry.Timestamp,
            Method: entry.Method,
            Url: entry.Url,
            Query: entry.Query,
            RequestBody: entry.RequestBody,
            ResponseStatus: entry.ResponseStatus,
            ResponseBody: entry.ResponseBody,
            Error: entry.Error);

        await trafficLogWriter.AppendFrontendAsync(record, cancellationToken);
        return NoContent();
    }
}
