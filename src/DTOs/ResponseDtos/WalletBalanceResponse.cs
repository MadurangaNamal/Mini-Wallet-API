namespace MiniWallet.API.DTOs.ResponseDtos;

public class WalletBalanceResponse
{
    public Guid WalletId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public decimal Balance { get; set; }
    public DateTime LastUpdatedAt { get; set; }
}
