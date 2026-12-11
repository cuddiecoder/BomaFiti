using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using BomaFiti.Services.Sms;

namespace BomaFiti.Models
{
    /// <summary>
    /// Group send: one message to everyone in the selected groups.
    ///
    /// Groups are identified by opaque string keys rather than integer IDs
    /// because they come from two different sources - dynamic groups computed
    /// at send time ("dyn:active-users") and stored address-book groups
    /// ("grp:12"). A single key space lets the UI treat them identically and
    /// the resolver decide how to expand each.
    /// </summary>
    public class SendGroupSmsViewModel
    {
        [Required(ErrorMessage = "Select at least one group.")]
        [Display(Name = "Send to")]
        public List<string> SelectedGroupKeys { get; set; } = new();

        [Required(ErrorMessage = "Enter a message.")]
        [Display(Name = "Message")]
        public string Message { get; set; } = string.Empty;

        [MaxLength(200)]
        [Display(Name = "Campaign name (optional)")]
        public string? CampaignName { get; set; }

        // ---- Populated by the controller for display; never posted ----
        public IReadOnlyList<RecipientGroupOption>? AvailableGroups { get; set; }
        public decimal CurrentBalance { get; set; }
        public string? SenderId { get; set; }
    }
}