using Microsoft.AspNetCore.Mvc;
using MiniWallet.API.DTOs.RequestDtos;
using MiniWallet.API.DTOs.ResponseDtos;
using MiniWallet.API.Enums;
using MiniWallet.API.Services;

namespace MiniWallet.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Produces("application/json")]
public class WalletsController : ControllerBase
{
    private readonly IWalletService _walletService;

    public WalletsController(IWalletService walletService)
    {
        _walletService = walletService ?? throw new ArgumentNullException(nameof(walletService));
    }

    [HttpPost]
    [ProducesResponseType(typeof(WalletResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<WalletResponse>> CreateWallet([FromBody] CreateWalletRequest request, CancellationToken ct)
    {
        var result = await _walletService.CreateWalletAsync(request, ct);
        return CreatedAtAction(nameof(GetBalance), new { walletId = result.WalletId }, result);
    }

    [HttpGet("{walletId:guid}/balance")]
    [ProducesResponseType(typeof(WalletBalanceResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WalletBalanceResponse>> GetBalance(Guid walletId, CancellationToken ct)
    {
        var result = await _walletService.GetBalanceAsync(walletId, ct);
        return Ok(result);
    }

    [HttpPost("{walletId:guid}/credit")]
    [ProducesResponseType(typeof(TransactionResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TransactionResponse>> CreditWallet(Guid walletId, [FromBody] CreditRequest request, CancellationToken ct)
    {
        var result = await _walletService.CreditAsync(walletId, request, ct);
        return CreatedAtAction(nameof(GetBalance), new { walletId }, result);
    }

    [HttpPost("{walletId:guid}/debit")]
    [ProducesResponseType(typeof(TransactionResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<TransactionResponse>> DebitWallet(Guid walletId, [FromBody] DebitRequest request, CancellationToken ct)
    {
        var result = await _walletService.DebitAsync(walletId, request, ct);
        return CreatedAtAction(nameof(GetBalance), new { walletId }, result);
    }

    [HttpPost("transfer")]
    [ProducesResponseType(typeof(TransferResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<TransferResponse>> Transfer([FromBody] TransferRequest request, CancellationToken ct)
    {
        var result = await _walletService.TransferAsync(request, ct);
        return CreatedAtAction(nameof(GetBalance), new { walletId = request.FromWalletId }, result);
    }

    [HttpGet("{walletId:guid}/transactions")]
    [ProducesResponseType(typeof(PagedResult<TransactionResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PagedResult<TransactionResponse>>> GetTransactionHistory(
        Guid walletId,
        [FromQuery] TransactionType? type,
        [FromQuery] DateTime? fromDate,
        [FromQuery] DateTime? toDate,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var query = new TransactionHistoryQuery
        {
            Type = type,
            FromDate = fromDate,
            ToDate = toDate,
            Page = page,
            PageSize = pageSize
        };

        var result = await _walletService.GetTransactionHistoryAsync(walletId, query, ct);
        return Ok(result);
    }
}
