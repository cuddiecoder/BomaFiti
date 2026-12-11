using System;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    /// <summary>
    /// Form model for creating and editing templates.
    ///
    /// Deliberately separate from the SmsTemplate entity. Binding a form
    /// directly to the entity makes ASP.NET validate every property on it -
    /// including the Company navigation reference, which the form has no
    /// business posting and which is non-nullable, so validation fails with a
    /// confusing "The Company field is required" that has nothing to do with
    /// anything the user typed.
    ///
    /// A view model carrying only the editable fields avoids that entirely,
    /// and stops a crafted post from setting CompanyId or TimesUsed.
    /// </summary>
    public class SmsTemplateViewModel
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Give the template a name.")]
        [MaxLength(150)]
        [Display(Name = "Name")]
        public string Name { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter the message body.")]
        [Display(Name = "Message")]
        public string Body { get; set; } = string.Empty;

        // ---- Display only ----
        public int TimesUsed { get; set; }
        public DateTime? LastUsedAtUtc { get; set; }
    }
}