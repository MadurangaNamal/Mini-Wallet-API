using MiniWallet.API.DTOs.ResponseDtos;
using MiniWallet.API.Models;

namespace MiniWallet.API.Mappings;

public static class WalletMappings
{
    public static WalletResponse ToResponse(this Wallet wallet) => new()
    {
        WalletId = wallet.Id,
        Name = wallet.Name,
        Email = wallet.Email,
        MobileNumber = wallet.MobileNumber,
        Balance = wallet.Balance,
        CreatedAt = wallet.CreatedAt,
        UpdatedAt = wallet.UpdatedAt
    };

    public static TransactionResponse ToResponse(this WalletTransaction t) => new()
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
