using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using MiniWallet.API.Data;
using MiniWallet.API.DTOs.RequestDtos;
using MiniWallet.API.DTOs.ResponseDtos;
using MiniWallet.API.Enums;
using MiniWallet.API.Exceptions;
using MiniWallet.API.Mappings;
using MiniWallet.API.Models;

namespace MiniWallet.API.Services;

public class WalletService : IWalletService
{
    private readonly MiniWalletDBContext _dbContext;
    private readonly IWalletRepository _repository;
    private readonly ILogger<WalletService> _logger;

    public WalletService(MiniWalletDBContext dbContext, IWalletRepository repository, ILogger<WalletService> logger)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _dbContext = dbContext;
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
            _logger.LogWarning("Duplicate wallet creation attempt for email {Email} / mobile {Mobile}",
                email, mobile);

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
        catch (DbUpdateException ex) when (ex.IsUniqueConstraintViolation())
        {
            _logger.LogWarning(ex, "Duplicate wallet creation attempt for email {Email} / mobile {Mobile}"
                , email, mobile);

            throw new ConflictAppException("A wallet already exists for this email or mobile number.");
        }

        return wallet.ToResponse();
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

    public Task<TransactionResponse> CreditAsync(Guid walletId, CreditRequest request, CancellationToken ct) =>
        ApplySingleEntryAsync(walletId, TransactionType.Credit, request.Amount,
            request.ReferenceId, request.Description, ct);

    public Task<TransactionResponse> DebitAsync(Guid walletId, DebitRequest request, CancellationToken ct) =>
        ApplySingleEntryAsync(walletId, TransactionType.Debit, request.Amount,
            request.ReferenceId, request.Description, ct);

    public async Task<PagedResult<TransactionResponse>> GetTransactionHistoryAsync(Guid walletId,
     TransactionHistoryQuery query, CancellationToken ct)
    {
        _logger.LogInformation("Retrieving transaction history for wallet {WalletId}. Page {Page}, " +
            "PageSize {PageSize}, Type {Type}, FromDate {FromDate}, ToDate {ToDate}",
            walletId, query.Page, query.PageSize, query.Type, query.FromDate, query.ToDate);

        var walletExists = await _dbContext.Wallets
            .AsNoTracking()
            .AnyAsync(w => w.Id == walletId, ct);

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
            .Select(t => t.ToResponse())
            .ToListAsync(ct);

        _logger.LogInformation("Transaction history retrieved for wallet {WalletId}. Total records {TotalCount}, " +
            "returned {ItemCount} on page {Page}", walletId, totalCount, items.Count, page);

        return new PagedResult<TransactionResponse>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    public async Task<TransferResponse> TransferAsync(TransferRequest request, CancellationToken ct)
    {
        _logger.LogInformation("Processing transfer from wallet {FromWalletId} to wallet {ToWalletId} with amount " +
            "{Amount}, reference {ReferenceId}",
            request.FromWalletId, request.ToWalletId, request.Amount, request.ReferenceId);

        ValidateTransfer(request);

        var strategy = _dbContext.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(ct);

            try
            {
                await EnsureNotDuplicateAsync(request, ct);

                var (fromWallet, toWallet) = await LockWalletsOrderedAsync(
                    request.FromWalletId, request.ToWalletId, ct);

                EnsureSufficientBalance(fromWallet, request);

                var transferId = Guid.NewGuid();
                var now = DateTime.UtcNow;

                var (debit, credit) = ApplyTransfer(fromWallet, toWallet, request, transferId, now);
                _dbContext.WalletTransactions.AddRange(debit, credit);

                await SaveAndCommitAsync(transaction, ct);

                _logger.LogInformation("Transfer {TransferId} completed successfully. " +
                    "From {FromWalletId}: {FromBalanceBefore} -> {FromBalanceAfter}, " +
                    "To {ToWalletId}: {ToBalanceBefore} -> {ToBalanceAfter}",
                    transferId, request.FromWalletId, debit.BalanceBefore, debit.BalanceAfter,
                    request.ToWalletId, credit.BalanceBefore, credit.BalanceAfter);

                return new TransferResponse
                {
                    TransferId = transferId,
                    Debit = debit.ToResponse(),
                    Credit = credit.ToResponse()
                };
            }
            catch (DbUpdateException ex) when (ex.IsUniqueConstraintViolation())
            {
                await transaction.SafeRollbackAsync(ct);

                var duplicate = await ResolveDuplicateAsync(ex, request, ct);
                if (duplicate is not null) throw duplicate;
                throw;
            }
        });
    }

    // ---- helpers ----------------------

    private static void ValidateTransfer(TransferRequest request)
    {
        if (request.Amount <= 0)
            throw new ValidationAppException("Amount must be greater than 0.");

        if (request.FromWalletId == request.ToWalletId)
            throw new ValidationAppException("Sender and receiver wallet cannot be the same.");
    }

    private async Task EnsureNotDuplicateAsync(TransferRequest request, CancellationToken ct)
    {
        var existing = await _repository.FindByReferenceAsync(request.FromWalletId, request.ReferenceId, ct);

        if (existing == null)
            return;

        _logger.LogWarning("Duplicate transfer request detected. Reference {ReferenceId} already processed " +
            "for wallet {FromWalletId} (transaction {TransactionId})",
            request.ReferenceId, request.FromWalletId, existing.Id);

        throw DuplicateTransferException(request, existing.Id);
    }

    private async Task<(Wallet fromWallet, Wallet toWallet)> LockWalletsOrderedAsync(Guid fromId, Guid toId, CancellationToken ct)
    {
        var (firstId, secondId) = fromId.CompareTo(toId) < 0
            ? (fromId, toId)
            : (toId, fromId);

        var first = await _repository.LockWalletAsync(firstId, ct)
            ?? throw new NotFoundException($"Wallet '{firstId}' was not found.");
        var second = await _repository.LockWalletAsync(secondId, ct)
            ?? throw new NotFoundException($"Wallet '{secondId}' was not found.");

        return first.Id == fromId ? (first, second) : (second, first);
    }

    private void EnsureSufficientBalance(Wallet fromWallet, TransferRequest request)
    {
        if (fromWallet.Balance >= request.Amount) return;

        _logger.LogWarning(
            "Insufficient balance for transfer. Wallet {FromWalletId}: current balance " +
            "{Balance}, requested transfer {Amount}",
            request.FromWalletId, fromWallet.Balance, request.Amount);

        throw new InsufficientBalanceException(
            $"Insufficient balance. Current balance is {fromWallet.Balance}" +
            $", requested transfer is {request.Amount}.");
    }

    private static (WalletTransaction debit, WalletTransaction credit) ApplyTransfer(Wallet fromWallet, Wallet toWallet,
        TransferRequest request, Guid transferId, DateTime now)
    {
        var fromBalanceBefore = fromWallet.Balance;
        fromWallet.Balance -= request.Amount;
        fromWallet.UpdatedAt = now;

        var toBalanceBefore = toWallet.Balance;
        toWallet.Balance += request.Amount;
        toWallet.UpdatedAt = now;

        var debit = WalletTransactionFactory.Create(
            fromWallet.Id, TransactionType.Debit, request.Amount,
            fromBalanceBefore, fromWallet.Balance,
            request.ReferenceId, request.Description, now, transferId, toWallet.Id);

        var credit = WalletTransactionFactory.Create(
            toWallet.Id, TransactionType.Credit, request.Amount,
            toBalanceBefore, toWallet.Balance,
            request.ReferenceId, request.Description, now, transferId, fromWallet.Id);

        return (debit, credit);
    }

    private async Task<ConflictAppException?> ResolveDuplicateAsync(DbUpdateException ex, TransferRequest request, CancellationToken ct)
    {
        _logger.LogWarning(ex,
            "Unique constraint violation during transfer from {FromWalletId} to {ToWalletId}",
            request.FromWalletId, request.ToWalletId);

        var existing = await _repository.FindByReferenceAsync(request.FromWalletId, request.ReferenceId, ct);

        if (existing is null)
            return null;

        return DuplicateTransferException(request, existing.Id);
    }

    private async Task<TransactionResponse> ApplySingleEntryAsync(Guid walletId, TransactionType type,
        decimal amount, string referenceId, string? description, CancellationToken ct)
    {
        var label = type.ToString().ToLowerInvariant();

        _logger.LogInformation("Processing {Type} transaction for wallet {WalletId} with amount {Amount}, " +
            "reference {ReferenceId}", label, walletId, amount, referenceId);

        if (amount <= 0)
            throw new ValidationAppException("Amount must be greater than 0.");

        var strategy = _dbContext.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(ct);

            try
            {
                var existing = await _repository.FindByReferenceAsync(walletId, referenceId, ct);

                if (existing is not null)
                {
                    _logger.LogWarning("Duplicate {Type} request detected. Reference {ReferenceId} already exists " +
                        "for wallet {WalletId} (transaction {TransactionId})", label, referenceId, walletId, existing.Id);

                    await transaction.RollbackAsync(ct);
                    throw new ConflictAppException($"A transaction with reference '{referenceId}' already exists " +
                        $"for this wallet (transaction id '{existing.Id}'). Duplicate {label} request was rejected.");
                }

                var wallet = await _repository.LockWalletAsync(walletId, ct)
                    ?? throw new NotFoundException($"Wallet '{walletId}' was not found.");

                if (type == TransactionType.Debit && wallet.Balance < amount)
                {
                    _logger.LogWarning("Insufficient balance for debit. Wallet {WalletId}: current balance {Balance}, " +
                        "requested debit {Amount}", walletId, wallet.Balance, amount);

                    await transaction.RollbackAsync(ct);
                    throw new InsufficientBalanceException(
                        $"Insufficient balance. Current balance is {wallet.Balance}, requested debit is {amount}.");
                }

                var balanceBefore = wallet.Balance;
                wallet.Balance += type == TransactionType.Credit ? amount : -amount;
                var now = DateTime.UtcNow;
                wallet.UpdatedAt = now;

                var entry = WalletTransactionFactory.Create(wallet.Id, type, amount, balanceBefore,
                    wallet.Balance, referenceId, description, now);

                _dbContext.WalletTransactions.Add(entry);

                await SaveAndCommitAsync(transaction, ct);

                _logger.LogInformation("{Type} transaction {TransactionId} completed for wallet {WalletId}. " +
                    "Balance: {BalanceBefore} -> {BalanceAfter}", label, entry.Id, wallet.Id, balanceBefore, wallet.Balance);

                return entry.ToResponse();
            }
            catch (DbUpdateException ex) when (ex.IsUniqueConstraintViolation())
            {
                _logger.LogWarning(ex, "Unique constraint violation during {Type} transaction for " +
                    "wallet {WalletId}", label, walletId);

                await transaction.SafeRollbackAsync(ct);
                return await HandleRaceOnDuplicateReferenceAsync(walletId, referenceId, ct);
            }
        });
    }

    private async Task<TransactionResponse> HandleRaceOnDuplicateReferenceAsync(Guid walletId, string referenceId
        , CancellationToken ct)
    {
        _logger.LogInformation("Handling race condition for reference {ReferenceId} on wallet {WalletId}"
            , referenceId, walletId);

        var existing = await _repository.FindByReferenceAsync(walletId, referenceId, ct);

        if (existing is not null)
        {
            _logger.LogInformation("Found existing transaction {TransactionId} for reference {ReferenceId}"
                , existing.Id, referenceId);

            throw new ConflictAppException(
                $"A transaction with reference '{referenceId}' already exists for this wallet " +
                $"(transaction id '{existing.Id}'). Duplicate request was rejected.");
        }

        _logger.LogError("Race condition detected but no existing transaction found for reference {ReferenceId}" +
            " on wallet {WalletId}", referenceId, walletId);

        throw new ConflictAppException($"Duplicate request detected for reference '{referenceId}'.");
    }

    private async Task SaveAndCommitAsync(IDbContextTransaction transaction, CancellationToken ct)
    {
        await _dbContext.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private static ConflictAppException DuplicateTransferException(TransferRequest request, Guid existingTransactionId) =>
        new($"A transfer with reference '{request.ReferenceId}' was already processed for wallet " +
            $"'{request.FromWalletId}' (transaction id '{existingTransactionId}'). Duplicate transfer request was rejected.");
}
