using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models;

public sealed class RegisterOwnerViewModel
{
    [Required, StringLength(200)]
    public string CompanyName { get; set; } = string.Empty;

    [Required, StringLength(200)]
    public string FullName { get; set; } = string.Empty;

    [Required, EmailAddress, StringLength(256)]
    public string Email { get; set; } = string.Empty;

    [Phone, StringLength(32)]
    public string? PhoneNumber { get; set; }

    [Required, DataType(DataType.Password), MinLength(12)]
    public string Password { get; set; } = string.Empty;

    [Required, DataType(DataType.Password), Compare(nameof(Password))]
    public string ConfirmPassword { get; set; } = string.Empty;
}
