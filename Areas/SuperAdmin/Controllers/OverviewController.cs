using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using Trustline.Boma.Data;
using Trustline.Boma.Models;

namespace BomaFiti.Areas.SuperAdmin.Controllers
{
    [Area("SuperAdmin")]
    [Authorize(Roles = AppRoles.AnyPlatform)]
    public class OverviewController : Controller
    {
        private readonly BomaPlatformDbContext _db;
        private readonly BomaDbContext _bomaDb;

        public OverviewController(BomaPlatformDbContext db, BomaDbContext bomaDb)
        {
            _db = db;
            _bomaDb = bomaDb;
        }

        public async Task<IActionResult> Index()
        {
            var now = DateTime.UtcNow;
            var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var nextMonth = monthStart.AddMonths(1);
            var landlordCompanies = _db.Companies.Where(company => company.Slug != BomaFiti.Data.Seed.DbSeeder.BomaPlatformCompanySlug);
            var totalCompanies = await landlordCompanies.CountAsync();
            var activeCompanies = await landlordCompanies.CountAsync(company => company.IsActive);
            var companies = await landlordCompanies.AsNoTracking()
                .OrderByDescending(company => company.CreatedAtUtc)
                .Select(company => new RecentCompanyItem
                {
                    Id = company.Id,
                    Name = company.Name,
                    IsActive = company.IsActive,
                    CreatedAtUtc = company.CreatedAtUtc,
                    TeamMembers = company.Users.Count(user => user.TenantId == null)
                })
                .ToListAsync();
            var companyIds = companies.Select(company => company.Id).ToArray();

            var propertyStats = await _bomaDb.Properties.AsNoTracking()
                .Where(property => companyIds.Contains(property.CompanyId))
                .GroupBy(property => property.CompanyId)
                .Select(group => new { CompanyId = group.Key, Total = group.Count(), Active = group.Count(property => property.IsActive) })
                .ToDictionaryAsync(item => item.CompanyId);
            var unitStats = await _bomaDb.Units.AsNoTracking()
                .Where(unit => companyIds.Contains(unit.Property.CompanyId) && unit.Property.IsActive)
                .GroupBy(unit => unit.Property.CompanyId)
                .Select(group => new { CompanyId = group.Key, Total = group.Count(), Occupied = group.Count(unit => unit.Status == UnitStatus.Occupied) })
                .ToDictionaryAsync(item => item.CompanyId);
            var leaseCounts = await _bomaDb.Leases.AsNoTracking()
                .Where(lease => lease.IsActive && companyIds.Contains(lease.Unit.Property.CompanyId))
                .GroupBy(lease => lease.Unit.Property.CompanyId)
                .Select(group => new { CompanyId = group.Key, Count = group.Count() })
                .ToDictionaryAsync(item => item.CompanyId, item => item.Count);
            var balances = await _bomaDb.Invoices.AsNoTracking()
                .Where(invoice => invoice.Status != InvoiceStatus.Void && companyIds.Contains(invoice.CompanyId) && invoice.TotalAmount > invoice.AmountPaid)
                .GroupBy(invoice => invoice.CompanyId)
                .Select(group => new { CompanyId = group.Key, Amount = group.Sum(invoice => invoice.TotalAmount - invoice.AmountPaid) })
                .ToDictionaryAsync(item => item.CompanyId, item => item.Amount);
            var collections = await _bomaDb.Payments.AsNoTracking()
                .Where(payment => payment.Status == PaymentStatus.Posted && payment.ReceivedDate >= monthStart &&
                    payment.ReceivedDate < nextMonth && companyIds.Contains(payment.CompanyId))
                .GroupBy(payment => payment.CompanyId)
                .Select(group => new { CompanyId = group.Key, Amount = group.Sum(payment => payment.Amount) })
                .ToDictionaryAsync(item => item.CompanyId, item => item.Amount);

            foreach (var company in companies)
            {
                propertyStats.TryGetValue(company.Id, out var properties);
                unitStats.TryGetValue(company.Id, out var units);
                company.Properties = properties?.Total ?? 0;
                company.ActiveProperties = properties?.Active ?? 0;
                company.Units = units?.Total ?? 0;
                company.OccupiedUnits = units?.Occupied ?? 0;
                company.ActiveLeases = leaseCounts.GetValueOrDefault(company.Id);
                company.OutstandingBalance = balances.GetValueOrDefault(company.Id);
                company.CollectionsThisMonth = collections.GetValueOrDefault(company.Id);
            }

            var model = new SuperAdminOverviewViewModel
            {
                TotalCompanies = totalCompanies,
                ActiveCompanies = activeCompanies,
                InactiveCompanies = totalCompanies - activeCompanies,
                TotalUsers = companies.Sum(company => company.TeamMembers),
                RecentCompanies = companies.Take(6).ToList(),
                BomaProperties = companies.Sum(company => company.Properties),
                BomaUnits = companies.Sum(company => company.Units),
                OccupiedBomaUnits = companies.Sum(company => company.OccupiedUnits),
                ActiveBomaLeases = companies.Sum(company => company.ActiveLeases),
                BomaOutstandingBalance = companies.Sum(company => company.OutstandingBalance),
                BomaCollectionsThisMonth = companies.Sum(company => company.CollectionsThisMonth),
                CompanyPerformance = companies
            };

            return View(model);
        }
    }

    public class SuperAdminOverviewViewModel
    {
        public int TotalCompanies { get; set; }
        public int ActiveCompanies { get; set; }
        public int InactiveCompanies { get; set; }
        public int TotalUsers { get; set; }
        public int BomaProperties { get; set; }
        public int BomaUnits { get; set; }
        public int OccupiedBomaUnits { get; set; }
        public int ActiveBomaLeases { get; set; }
        public decimal BomaOutstandingBalance { get; set; }
        public decimal BomaCollectionsThisMonth { get; set; }
        public List<RecentCompanyItem> RecentCompanies { get; set; } = new();
        public List<RecentCompanyItem> CompanyPerformance { get; set; } = new();
    }

    public class RecentCompanyItem
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public int TeamMembers { get; set; }
        public int Properties { get; set; }
        public int ActiveProperties { get; set; }
        public int Units { get; set; }
        public int OccupiedUnits { get; set; }
        public int ActiveLeases { get; set; }
        public decimal OutstandingBalance { get; set; }
        public decimal CollectionsThisMonth { get; set; }
    }
}
