namespace MiniWallet.API.DTOs.ResponseDtos;

public class TransferResponse
{
    public Guid TransferId { get; set; }
    public TransactionResponse Debit { get; set; } = null!;
    public TransactionResponse Credit { get; set; } = null!;
}
