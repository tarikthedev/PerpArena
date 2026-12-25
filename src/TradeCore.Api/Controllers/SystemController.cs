using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using TradeCore.Application.Abstractions;

namespace TradeCore.Api.Controllers;

[ApiController]
[Route("api/v1/system")]
public sealed class SystemController : ControllerBase
{
    private static readonly string Version =
        Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0.1.0";

    private readonly IClock _clock;
    private readonly IHostEnvironment _environment;

    public SystemController(IClock clock, IHostEnvironment environment)
    {
        _clock = clock;
        _environment = environment;
    }

    [HttpGet("info")]
    [ProducesResponseType(typeof(SystemInfoResponse), StatusCodes.Status200OK)]
    public ActionResult<SystemInfoResponse> GetInfo()
    {
        var response = new SystemInfoResponse(
            Service: "TradeCoreEngine",
            Environment: _environment.EnvironmentName,
            Version: Version,
            TimestampUtc: _clock.UtcNow);

        return Ok(response);
    }
}

public sealed record SystemInfoResponse(
    string Service,
    string Environment,
    string Version,
    DateTimeOffset TimestampUtc);
