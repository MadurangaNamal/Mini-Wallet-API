using System.ComponentModel.DataAnnotations;

namespace MiniWallet.API.DTOs.RequestDtos;

public class CreateWalletRequest
{
    [Required]
    [StringLength(150, MinimumLength = 1)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [EmailAddress]
    [StringLength(254)]
    public string Email { get; set; } = string.Empty;

    [Required]
    [Phone]
    [StringLength(20, MinimumLength = 7)]
    public string MobileNumber { get; set; } = string.Empty;

    [Range(0, double.MaxValue, ErrorMessage = "InitialBalance cannot be negative.")]
    public decimal InitialBalance { get; set; } = 0m;
}
