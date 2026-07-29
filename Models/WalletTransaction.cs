using MiniWallet.API.Enums;

namespace MiniWallet.API.Models;

public class WalletTransaction
{
    public Guid Id { get; set; }
    public Guid WalletId { get; set; }
    public Wallet? Wallet { get; set; }
    public TransactionType Type { get; set; }
    public decimal Amount { get; set; }
    public decimal BalanceBefore { get; set; }
    public decimal BalanceAfter { get; set; }
    public string ReferenceId { get; set; } = string.Empty;
    public TransactionStatus Status { get; set; }
    public Guid? TransferId { get; set; }
    public Guid? CounterpartyWalletId { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }
}
