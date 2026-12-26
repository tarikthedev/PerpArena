using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PerpArena.Api.Extensions;
using PerpArena.Application.Modules.MarketData;

namespace PerpArena.Api.Controllers;

[AllowAnonymous]
[ApiController]
[Route("api/v1/instruments")]
public sealed class InstrumentsController : ControllerBase
{
    private readonly IInstrumentService _instrumentService;

    public InstrumentsController(IInstrumentService instrumentService)
    {
        _instrumentService = instrumentService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<InstrumentResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll(CancellationToken cancellationToken)
    {
        var result = await _instrumentService.GetAllActiveAsync(cancellationToken);
        return result.ToActionResult(this);
    }

    [HttpGet("{symbol}")]
    [ProducesResponseType(typeof(InstrumentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetBySymbol(string symbol, CancellationToken cancellationToken)
    {
        var result = await _instrumentService.GetBySymbolAsync(symbol, cancellationToken);
        return result.ToActionResult(this);
    }

    [HttpGet("{symbol}/candles")]
    [ProducesResponseType(typeof(InstrumentCandlesResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCandles(
        string symbol,
        [FromQuery] string interval = "1m",
        [FromQuery] int limit = 180,
        CancellationToken cancellationToken = default)
    {
        var result = await _instrumentService.GetCandlesAsync(symbol, interval, limit, cancellationToken);
        return result.ToActionResult(this);
    }
}
