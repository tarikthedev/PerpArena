using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PerpArena.Api.Extensions;
using PerpArena.Application.Modules.Accounts;

namespace PerpArena.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/v1/accounts")]
public sealed class AccountsController : ControllerBase
{
    private readonly IAccountService _accountService;

    public AccountsController(IAccountService accountService)
    {
        _accountService = accountService;
    }

    [HttpGet("me")]
    [ProducesResponseType(typeof(AccountSummaryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetMyAccount(CancellationToken cancellationToken)
    {
        var result = await _accountService.GetMyAccountAsync(cancellationToken);
        return result.ToActionResult(this);
    }

    [HttpGet("me/ledger")]
    [ProducesResponseType(typeof(LedgerPageResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetMyLedger(
        [FromQuery] long? beforeSequence,
        [FromQuery] int pageSize = 25,
        CancellationToken cancellationToken = default)
    {
        var result = await _accountService.GetMyLedgerHistoryAsync(beforeSequence, pageSize, cancellationToken);
        return result.ToActionResult(this);
    }
}
