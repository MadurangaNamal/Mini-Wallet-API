using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using MiniWallet.API.Data;
using MiniWallet.API.DTOs.RequestDtos;
using MiniWallet.API.DTOs.ResponseDtos;
using MiniWallet.API.Enums;
using MiniWallet.API.Exceptions;
using MiniWallet.API.Models;

namespace MiniWallet.API.Services;

public class WalletService : IWalletService
{
    private readonly MiniWalletDBContext _dbContext;
    private readonly ILogger<WalletService> _logger;

    protected MiniWalletDBContext DBContext => _dbContext; // Expose the DBContext for testing purpose

    public WalletService(MiniWalletDBContext dbContext, ILogger<WalletService> logger)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _logger = logger;
    }

    public async Task<WalletResponse> CreateWalletAsync(CreateWalletRequest request, CancellationToken ct)
    {
        _logger.LogInformation("Creating wallet for email {Email} with initial balance {InitialBalance}",
            request.Email, request.InitialBalance);

        var email = request.Email.Trim().ToLowerInvariant();
        var mobile = request.MobileNumber.Trim();

        var alreadyExists = await _dbContext.Wallets
            .AsNoTracking()
            .AnyAsync(w => w.Email == email || w.MobileNumber == mobile, ct);

        if (alreadyExists)
        {
            _logger.LogWarning("Duplicate wallet creation attempt for email {Email} / mobile {Mobile}", email, mobile);
            throw new ConflictAppException("A wallet already exists for this email or mobile number.");
        }

        var wallet = new Wallet
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            Email = email,
            MobileNumber = mobile,
            Balance = request.InitialBalance,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _dbContext.Wallets.Add(wallet);

        try
        {
            await _dbContext.SaveChangesAsync(ct);

            _logger.LogInformation("Wallet {WalletId} created successfully for email {Email}",
                wallet.Id, email);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            _logger.LogWarning(ex, "Duplicate wallet creation attempt for email {Email} / mobile {Mobile}"
                , email, mobile);

            throw new ConflictAppException("A wallet already exists for this email or mobile number.");
        }

        return ToWalletResponse(wallet);
    }

    public async Task<WalletBalanceResponse> GetBalanceAsync(Guid walletId, CancellationToken ct)
    {
        _logger.LogInformation("Retrieving balance for wallet {WalletId}", walletId);

        var wallet = await _dbContext.Wallets
            .AsNoTracking()
            .SingleOrDefaultAsync(w => w.Id == walletId, ct)
            ?? throw new NotFoundException($"Wallet '{walletId}' was not found.");

        _logger.LogInformation("Balance retrieved for wallet {WalletId}: {Balance}", wallet.Id, wallet.Balance);

        return new WalletBalanceResponse
        {
            WalletId = wallet.Id,
            UserName = wallet.Name,
            Balance = wallet.Balance,
            LastUpdatedAt = wallet.UpdatedAt
        };
    }

    public async Task<TransactionResponse> CreditAsync(Guid walletId, CreditRequest request, CancellationToken ct)
    {
        _logger.LogInformation("Processing credit transaction for wallet {WalletId} with amount {Amount}, reference {ReferenceId}",
            walletId, request.Amount, request.ReferenceId);

        if (request.Amount <= 0)
            throw new ValidationAppException("Amount must be greater than 0.");

        var strategy = _dbContext.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(ct);

            try
            {
                var existing = await FindByReferenceAsync(walletId, request.ReferenceId, ct);

                if (existing is not null)
                {
                    _logger.LogWarning("Duplicate credit request detected. Reference {ReferenceId} already exists for wallet " +
                        "{WalletId} (transaction {TransactionId})",
                        request.ReferenceId, walletId, existing.Id);

                    await transaction.RollbackAsync(ct);
                    throw new ConflictAppException($"A transaction with reference '{request.ReferenceId}' already exists for this wallet " +
                        $"(transaction id '{existing.Id}'). Duplicate credit request was rejected.");
                }

                var wallet = await LockWalletAsync(walletId, ct)
                    ?? throw new NotFoundException($"Wallet '{walletId}' was not found.");

                var balanceBefore = wallet.Balance;
                wallet.Balance += request.Amount;
                wallet.UpdatedAt = DateTime.UtcNow;

                var entry = new WalletTransaction
                {
                    Id = Guid.NewGuid(),
                    WalletId = wallet.Id,
                    Type = TransactionType.Credit,
                    Amount = request.Amount,
                    BalanceBefore = balanceBefore,
                    BalanceAfter = wallet.Balance,
                    ReferenceId = request.ReferenceId,
                    Status = TransactionStatus.Success,
                    Description = request.Description,
                    CreatedAt = DateTime.UtcNow
                };

                _dbContext.WalletTransactions.Add(entry);

                await SaveAndCommitAsync(transaction, ct);

                _logger.LogInformation("Credit transaction {TransactionId} completed for wallet {WalletId}. Balance: {BalanceBefore} -> {BalanceAfter}",
                    entry.Id, wallet.Id, balanceBefore, wallet.Balance);

                return ToTransactionResponse(entry);
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
            {
                _logger.LogWarning(ex, "Unique constraint violation during credit transaction for wallet {WalletId}", walletId);

                await SafeRollbackAsync(transaction, ct);
                return await HandleRaceOnDuplicateReferenceAsync(walletId, request.ReferenceId, ct);
            }
        });
    }

    public async Task<TransactionResponse> DebitAsync(Guid walletId, DebitRequest request, CancellationToken ct)
    {
        _logger.LogInformation("Processing debit transaction for wallet {WalletId} with amount {Amount}, reference {ReferenceId}",
            walletId, request.Amount, request.ReferenceId);

        if (request.Amount <= 0)
            throw new ValidationAppException("Amount must be greater than 0.");

        var strategy = _dbContext.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(ct);

            try
            {
                var existing = await FindByReferenceAsync(walletId, request.ReferenceId, ct);

                if (existing is not null)
                {
                    _logger.LogWarning("Duplicate debit request detected. Reference {ReferenceId} already exists for wallet " +
                        "{WalletId} (transaction {TransactionId})",
                        request.ReferenceId, walletId, existing.Id);

                    await transaction.RollbackAsync(ct);
                    throw new ConflictAppException($"A transaction with reference '{request.ReferenceId}' already exists for this wallet " +
                        $"(transaction id '{existing.Id}'). Duplicate debit request was rejected.");
                }

                var wallet = await LockWalletAsync(walletId, ct)
                    ?? throw new NotFoundException($"Wallet '{walletId}' was not found.");

                if (wallet.Balance < request.Amount)
                {
                    _logger.LogWarning("Insufficient balance for debit. Wallet {WalletId}: current balance {Balance}, requested debit {Amount}",
                        walletId, wallet.Balance, request.Amount);

                    await transaction.RollbackAsync(ct);
                    throw new InsufficientBalanceException(
                        $"Insufficient balance. Current balance is {wallet.Balance}, requested debit is {request.Amount}.");
                }

                var balanceBefore = wallet.Balance;
                wallet.Balance -= request.Amount;
                wallet.UpdatedAt = DateTime.UtcNow;

                var entry = new WalletTransaction
                {
                    Id = Guid.NewGuid(),
                    WalletId = wallet.Id,
                    Type = TransactionType.Debit,
                    Amount = request.Amount,
                    BalanceBefore = balanceBefore,
                    BalanceAfter = wallet.Balance,
                    ReferenceId = request.ReferenceId,
                    Status = TransactionStatus.Success,
                    Description = request.Description,
                    CreatedAt = DateTime.UtcNow
                };

                _dbContext.WalletTransactions.Add(entry);

                await SaveAndCommitAsync(transaction, ct);

                _logger.LogInformation("Debit transaction {TransactionId} completed for wallet {WalletId}. Balance: {BalanceBefore} -> {BalanceAfter}",
                    entry.Id, wallet.Id, balanceBefore, wallet.Balance);

                return ToTransactionResponse(entry);
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
            {
                _logger.LogWarning(ex, "Unique constraint violation during debit transaction for wallet {WalletId}", walletId);

                await SafeRollbackAsync(transaction, ct);
                return await HandleRaceOnDuplicateReferenceAsync(walletId, request.ReferenceId, ct);
            }
        });
    }
    public async Task<TransferResponse> TransferAsync(TransferRequest request, CancellationToken ct)
    {
        _logger.LogInformation("Processing transfer from wallet {FromWalletId} to wallet {ToWalletId} with amount " +
            "{Amount}, reference {ReferenceId}",
            request.FromWalletId, request.ToWalletId, request.Amount, request.ReferenceId);

        if (request.Amount <= 0)
            throw new ValidationAppException("Amount must be greater than 0.");

        if (request.FromWalletId == request.ToWalletId)
            throw new ValidationAppException("Sender and receiver wallet cannot be the same.");

        var strategy = _dbContext.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(ct);

            try
            {
                var existingDebit = await FindByReferenceAsync(request.FromWalletId, request.ReferenceId, ct);

                if (existingDebit is not null)
                {
                    _logger.LogWarning("Duplicate transfer request detected. Reference {ReferenceId} already processed for wallet " +
                        "{FromWalletId} (transaction {TransactionId})",
                        request.ReferenceId, request.FromWalletId, existingDebit.Id);

                    await transaction.RollbackAsync(ct);
                    throw new ConflictAppException(
                        $"A transfer with reference '{request.ReferenceId}' was already processed for wallet " +
                        $"'{request.FromWalletId}' (transaction id '{existingDebit.Id}'). Duplicate transfer request was rejected.");
                }

                var (firstId, secondId) = request.FromWalletId.CompareTo(request.ToWalletId) < 0
                    ? (request.FromWalletId, request.ToWalletId)
                    : (request.ToWalletId, request.FromWalletId);

                var first = await LockWalletAsync(firstId, ct)
                    ?? throw new NotFoundException($"Wallet '{firstId}' was not found.");
                var second = await LockWalletAsync(secondId, ct)
                    ?? throw new NotFoundException($"Wallet '{secondId}' was not found.");

                var fromWallet = first.Id == request.FromWalletId ? first : second;
                var toWallet = first.Id == request.ToWalletId ? first : second;

                if (fromWallet.Balance < request.Amount)
                {
                    _logger.LogWarning("Insufficient balance for transfer. Wallet {FromWalletId}: current balance " +
                        "{Balance}, requested transfer {Amount}",
                        request.FromWalletId, fromWallet.Balance, request.Amount);

                    await transaction.RollbackAsync(ct);
                    throw new InsufficientBalanceException(
                        $"Insufficient balance. Current balance is {fromWallet.Balance}, requested transfer is {request.Amount}.");
                }

                var transferId = Guid.NewGuid();
                var now = DateTime.UtcNow;

                var fromBalanceBefore = fromWallet.Balance;
                fromWallet.Balance -= request.Amount;
                fromWallet.UpdatedAt = now;

                var toBalanceBefore = toWallet.Balance;
                toWallet.Balance += request.Amount;
                toWallet.UpdatedAt = now;

                var debitEntry = new WalletTransaction
                {
                    Id = Guid.NewGuid(),
                    WalletId = fromWallet.Id,
                    Type = TransactionType.Debit,
                    Amount = request.Amount,
                    BalanceBefore = fromBalanceBefore,
                    BalanceAfter = fromWallet.Balance,
                    ReferenceId = request.ReferenceId,
                    Status = TransactionStatus.Success,
                    TransferId = transferId,
                    CounterpartyWalletId = toWallet.Id,
                    Description = request.Description,
                    CreatedAt = now
                };

                var creditEntry = new WalletTransaction
                {
                    Id = Guid.NewGuid(),
                    WalletId = toWallet.Id,
                    Type = TransactionType.Credit,
                    Amount = request.Amount,
                    BalanceBefore = toBalanceBefore,
                    BalanceAfter = toWallet.Balance,
                    ReferenceId = request.ReferenceId,
                    Status = TransactionStatus.Success,
                    TransferId = transferId,
                    CounterpartyWalletId = fromWallet.Id,
                    Description = request.Description,
                    CreatedAt = now
                };

                _dbContext.WalletTransactions.AddRange(debitEntry, creditEntry);

                await SaveAndCommitAsync(transaction, ct);

                _logger.LogInformation("Transfer {TransferId} completed successfully. " +
                    "From {FromWalletId}: {FromBalanceBefore} -> {FromBalanceAfter}, To {ToWalletId}: {ToBalanceBefore} -> {ToBalanceAfter}",
                    transferId, request.FromWalletId, fromBalanceBefore, fromWallet.Balance, request.ToWalletId, toBalanceBefore, toWallet.Balance);

                return new TransferResponse
                {
                    TransferId = transferId,
                    Debit = ToTransactionResponse(debitEntry),
                    Credit = ToTransactionResponse(creditEntry)
                };
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
            {
                _logger.LogWarning(ex, "Unique constraint violation during transfer from {FromWalletId} to {ToWalletId}",
                    request.FromWalletId, request.ToWalletId);

                await SafeRollbackAsync(transaction, ct);
                var existing = await FindByReferenceAsync(request.FromWalletId, request.ReferenceId, ct);

                if (existing is not null)
                {
                    throw new ConflictAppException(
                        $"A transfer with reference '{request.ReferenceId}' was already processed for wallet " +
                        $"'{request.FromWalletId}' (transaction id '{existing.Id}'). Duplicate transfer request was rejected.");
                }

                throw;
            }
        });
    }

    public async Task<PagedResult<TransactionResponse>> GetTransactionHistoryAsync(Guid walletId,
        TransactionHistoryQuery query, CancellationToken ct)
    {
        _logger.LogInformation("Retrieving transaction history for wallet {WalletId}. Page {Page}, PageSize {PageSize}, " +
            "Type {Type}, FromDate {FromDate}, ToDate {ToDate}",
            walletId, query.Page, query.PageSize, query.Type, query.FromDate, query.ToDate);

        var walletExists = await _dbContext.Wallets.AsNoTracking().AnyAsync(w => w.Id == walletId, ct);

        if (!walletExists)
            throw new NotFoundException($"Wallet '{walletId}' was not found.");

        var page = query.Page < 1 ? 1 : query.Page;
        var pageSize = query.PageSize is < 1 or > 200 ? 20 : query.PageSize;

        var q = _dbContext.WalletTransactions.AsNoTracking().Where(t => t.WalletId == walletId);

        if (query.Type.HasValue)
            q = q.Where(t => t.Type == query.Type.Value);
        if (query.FromDate.HasValue)
            q = q.Where(t => t.CreatedAt >= query.FromDate.Value);
        if (query.ToDate.HasValue)
            q = q.Where(t => t.CreatedAt <= query.ToDate.Value);

        var totalCount = await q.LongCountAsync(ct);

        var items = await q
            .OrderByDescending(t => t.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(t => ToTransactionResponse(t))
            .ToListAsync(ct);

        _logger.LogInformation("Transaction history retrieved for wallet {WalletId}. Total records {TotalCount}, returned {ItemCount} on page {Page}",
            walletId, totalCount, items.Count, page);

        return new PagedResult<TransactionResponse>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    // ---- helpers ----------------------------------------------------------

    protected virtual async Task<Wallet?> LockWalletAsync(Guid walletId, CancellationToken ct)
    {
        return await _dbContext.Wallets
            .FromSqlInterpolated($"SELECT * FROM Wallets WITH (UPDLOCK, ROWLOCK) WHERE Id = {walletId}")
            .SingleOrDefaultAsync(ct);
    }

    private async Task<WalletTransaction?> FindByReferenceAsync(Guid walletId, string referenceId, CancellationToken ct)
    {
        return await _dbContext.WalletTransactions
            .AsNoTracking()
            .SingleOrDefaultAsync(t => t.WalletId == walletId && t.ReferenceId == referenceId, ct);
    }

    private async Task<TransactionResponse> HandleRaceOnDuplicateReferenceAsync(Guid walletId, string referenceId, CancellationToken ct)
    {
        _logger.LogInformation("Handling race condition for reference {ReferenceId} on wallet {WalletId}", referenceId, walletId);

        var existing = await FindByReferenceAsync(walletId, referenceId, ct);

        if (existing is not null)
        {
            _logger.LogInformation("Found existing transaction {TransactionId} for reference {ReferenceId}", existing.Id, referenceId);

            throw new ConflictAppException(
                $"A transaction with reference '{referenceId}' already exists for this wallet " +
                $"(transaction id '{existing.Id}'). Duplicate request was rejected.");
        }

        _logger.LogError("Race condition detected but no existing transaction found for reference {ReferenceId} on wallet {WalletId}",
            referenceId, walletId);

        throw new ConflictAppException($"Duplicate request detected for reference '{referenceId}'.");
    }

    private async Task SaveAndCommitAsync(IDbContextTransaction transaction, CancellationToken ct)
    {
        await _dbContext.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private static async Task SafeRollbackAsync(IDbContextTransaction transaction, CancellationToken ct)
    {
        try
        {
            await transaction.RollbackAsync(ct);
        }
        catch
        {
            // Ignore rollback exceptions to avoid masking the original exception
        }
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        return ex.InnerException is SqlException sqlEx &&
               (sqlEx.Number == 2601 || sqlEx.Number == 2627);
    }

    private static WalletResponse ToWalletResponse(Wallet wallet) => new()
    {
        WalletId = wallet.Id,
        Name = wallet.Name,
        Email = wallet.Email,
        MobileNumber = wallet.MobileNumber,
        Balance = wallet.Balance,
        CreatedAt = wallet.CreatedAt,
        UpdatedAt = wallet.UpdatedAt
    };

    private static TransactionResponse ToTransactionResponse(WalletTransaction t) => new()
    {
        TransactionId = t.Id,
        WalletId = t.WalletId,
        Type = t.Type,
        Amount = t.Amount,
        BalanceBefore = t.BalanceBefore,
        BalanceAfter = t.BalanceAfter,
        ReferenceId = t.ReferenceId,
        Status = t.Status,
        TransferId = t.TransferId,
        CounterpartyWalletId = t.CounterpartyWalletId,
        Description = t.Description,
        CreatedAt = t.CreatedAt
    };
}
