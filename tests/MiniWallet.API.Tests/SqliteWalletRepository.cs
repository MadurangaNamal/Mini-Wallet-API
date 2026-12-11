using Microsoft.EntityFrameworkCore;
using MiniWallet.API.Data;
using MiniWallet.API.Models;

namespace MiniWallet.API.Tests;

/// <summary>
/// Test repository: bypasses SQL Server's UPDLOCK/ROWLOCK hint, which SQLite doesn't support.
/// </summary>
internal class SqliteWalletRepository : IWalletRepository
{
    private readonly MiniWalletDBContext _dbContext;
    private readonly WalletRepository _inner;

    public SqliteWalletRepository(MiniWalletDBContext dbContext)
    {
        _dbContext = dbContext;
        _inner = new WalletRepository(dbContext);
    }

    // Plain tracked query (no lock hint). Must be tracked so the service's balance changes get saved.
    public Task<Wallet?> LockWalletAsync(Guid walletId, CancellationToken ct) =>
        _dbContext.Wallets.SingleOrDefaultAsync(w => w.Id == walletId, ct);

    // Delegate to the real implementation so its query is still exercised.
    public Task<WalletTransaction?> FindByReferenceAsync(Guid walletId, string referenceId, CancellationToken ct) =>
        _inner.FindByReferenceAsync(walletId, referenceId, ct);
}
