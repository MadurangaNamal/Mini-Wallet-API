using System.ComponentModel.DataAnnotations;

namespace MiniWallet.API.DTOs.RequestDtos;

public class TransferRequest
{
    [Required]
    public required Guid FromWalletId { get; set; }

    [Required]
    public required Guid ToWalletId { get; set; }

    [Range(0.01, double.MaxValue, ErrorMessage = "Amount must be greater than 0.")]
    public decimal Amount { get; set; }

    [Required]
    [StringLength(100, MinimumLength = 1)]
    public string ReferenceId { get; set; } = string.Empty;

    [StringLength(250)]
    public string? Description { get; set; }
}
