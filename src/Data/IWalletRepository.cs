using MiniWallet.API.Models;

namespace MiniWallet.API.Data;

public interface IWalletRepository
{
    Task<Wallet?> LockWalletAsync(Guid walletId, CancellationToken ct);
    Task<WalletTransaction?> FindByReferenceAsync(Guid walletId, string referenceId, CancellationToken ct);
}
