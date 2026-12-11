using System;
using System.Collections.Generic;
using Trustline.Boma.Models;

namespace BomaFiti.Areas.Boma.ViewModels
{
    // What the browser posts back for each row of the grid.
    public class MeterReadingRowInput
    {
        public int UnitId { get; set; }
        public decimal? CurrentReading { get; set; }
        public bool MeterReset { get; set; }
        public decimal? PreviousReading { get; set; }
    }

    public class MeterReadingGridRow
    {
        public int UnitId { get; set; }
        public string UnitNumber { get; set; } = string.Empty;
        public string UnitTypeName { get; set; } = string.Empty;
        public string TenantName { get; set; } = string.Empty;
        public decimal? PreviousReading { get; set; }     // null = no reading yet (opening)
        public DateTime? LastReadingDate { get; set; }
        public decimal? CurrentReading { get; set; }
        public bool MeterReset { get; set; }
        public string? TenantPhone { get; set; }
        public decimal? EnteredPrevious { get; set; }
        public bool IsReadThisMonth { get; set; }
        public decimal? SavedCurrentReading { get; set; }
    }

    public class MeterReadingGridViewModel
    {
        public List<Property> Properties { get; set; } = new();
        public Property? Property { get; set; }
        public DateTime ReadingDate { get; set; }
        public List<DateTime> AvailableMonths { get; set; } = new();
        public decimal? RatePerUnit { get; set; }
        public int FlaggedCount { get; set; }
        public List<MeterReadingGridRow> Rows { get; set; } = new();
        public List<string> Errors { get; set; } = new();
    }
}
