using System;
using System.Collections.Generic;
using BomaFiti.Models;

namespace BomaFiti.Models
{
    public sealed class SmsLogsViewModel
    {
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public string? Status { get; set; }
        public string? Search { get; set; }
        public int Page { get; set; }
        public int PageSize { get; set; } = 50;
        public int TotalRows { get; set; }
        public List<SmsMessage> Messages { get; set; } = new();
        public List<SmsCampaign> FailedCampaigns { get; set; } = new();
        public int PageCount => Math.Max(1, (int)Math.Ceiling(TotalRows / (double)PageSize));
    }
}
