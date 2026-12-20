using System.ComponentModel.DataAnnotations;

namespace Trustline.Boma.Models;

/// <summary>One staff member's permission to work with one company property.</summary>
public sealed class UserPropertyAccess
{
    [Required, MaxLength(450)]
    public string UserId { get; set; } = string.Empty;
    /// <summary>Zero is the explicit all-properties grant; no rows also means legacy full access.</summary>
    public int PropertyId { get; set; }
}
