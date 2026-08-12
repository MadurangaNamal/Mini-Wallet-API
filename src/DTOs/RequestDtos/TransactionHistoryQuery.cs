using MiniWallet.API.Enums;

namespace MiniWallet.API.DTOs.RequestDtos;

public class TransactionHistoryQuery
{
    public TransactionType? Type { get; set; }
    public DateTime? FromDate { get; set; }
    public DateTime? ToDate { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}
