using MiniWallet.API.DTOs.RequestDtos;
using MiniWallet.API.DTOs.ResponseDtos;

namespace MiniWallet.API.Services;

public interface IWalletService
{
    Task<WalletResponse> CreateWalletAsync(CreateWalletRequest request, CancellationToken ct);
    Task<WalletBalanceResponse> GetBalanceAsync(Guid walletId, CancellationToken ct);
    Task<TransactionResponse> CreditAsync(Guid walletId, CreditRequest request, CancellationToken ct);
    Task<TransactionResponse> DebitAsync(Guid walletId, DebitRequest request, CancellationToken ct);
    Task<TransferResponse> TransferAsync(TransferRequest request, CancellationToken ct);
    Task<PagedResult<TransactionResponse>> GetTransactionHistoryAsync(
        Guid walletId, TransactionHistoryQuery query, CancellationToken ct);
}
