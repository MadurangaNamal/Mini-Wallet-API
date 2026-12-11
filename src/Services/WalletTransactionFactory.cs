using MiniWallet.API.Enums;
using MiniWallet.API.Models;

namespace MiniWallet.API.Services;

internal static class WalletTransactionFactory
{
#pragma warning disable S107
    public static WalletTransaction Create(Guid walletId, TransactionType type, decimal amount,
        decimal balanceBefore, decimal balanceAfter,
        string referenceId, string? description, DateTime createdAt,
        Guid? transferId = null, Guid? counterpartyWalletId = null) =>
        new()
        {
            Id = Guid.NewGuid(),
            WalletId = walletId,
            Type = type,
            Amount = amount,
            BalanceBefore = balanceBefore,
            BalanceAfter = balanceAfter,
            ReferenceId = referenceId,
            Status = TransactionStatus.Success,
            TransferId = transferId,
            CounterpartyWalletId = counterpartyWalletId,
            Description = description,
            CreatedAt = createdAt
        };
#pragma warning restore S107
}
