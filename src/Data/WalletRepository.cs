using Microsoft.EntityFrameworkCore;
using MiniWallet.API.Models;

namespace MiniWallet.API.Data;

public class WalletRepository : IWalletRepository
{
    private readonly MiniWalletDBContext _dbContext;

    public WalletRepository(MiniWalletDBContext dbContext) => _dbContext = dbContext;

    public Task<Wallet?> LockWalletAsync(Guid walletId, CancellationToken ct) =>
            _dbContext.Wallets
            .FromSqlInterpolated($"SELECT * FROM Wallets WITH (UPDLOCK, ROWLOCK) WHERE Id = {walletId}")
            .SingleOrDefaultAsync(ct);

    public Task<WalletTransaction?> FindByReferenceAsync(Guid walletId, string referenceId, CancellationToken ct) =>
        _dbContext.WalletTransactions
        .AsNoTracking()
        .SingleOrDefaultAsync(t => t.WalletId == walletId && t.ReferenceId == referenceId, ct);
}
