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
            var totalCompanies = await _db.Companies.CountAsync();
            var activeCompanies = await _db.Companies.CountAsync(company => company.IsActive);
            var modules = await _db.Modules.AsNoTracking().OrderBy(module => module.Name).ToListAsync();
            var moduleCounts = await _db.CompanyModules.AsNoTracking()
                .GroupBy(link => link.ModuleId)
                .Select(group => new { ModuleId = group.Key, Count = group.Count() })
                .ToDictionaryAsync(item => item.ModuleId, item => item.Count);

            var moduleAdoption = modules.Select(module =>
            {
                var companyCount = moduleCounts.GetValueOrDefault(module.Id);
                return new ModuleAdoptionItem
                {
                    ModuleName = module.Name,
                    CompanyCount = companyCount,
                    Percentage = totalCompanies > 0 ? (int)Math.Round(companyCount * 100.0 / totalCompanies) : 0
                };
            }).ToList();

            var recentCompanies = await _db.Companies.AsNoTracking()
                .OrderByDescending(company => company.CreatedAtUtc)
                .Take(6)
                .Select(company => new RecentCompanyItem
                {
                    Id = company.Id,
                    Name = company.Name,
                    IsActive = company.IsActive,
                    CreatedAtUtc = company.CreatedAtUtc,
                    TeamMembers = company.Users.Count()
                })
                .ToListAsync();

            var recentCompanyIds = recentCompanies.Select(company => company.Id).ToList();
            var recentModuleLinks = await _db.CompanyModules.AsNoTracking()
                .Where(link => recentCompanyIds.Contains(link.CompanyId))
                .Include(link => link.Module)
                .ToListAsync();

            foreach (var company in recentCompanies)
            {
                company.Modules = recentModuleLinks
                    .Where(link => link.CompanyId == company.Id)
                    .Select(link => link.Module.Name)
                    .OrderBy(name => name)
                    .ToList();
            }

            var allUnits = _bomaDb.Units.AsNoTracking();
            var model = new SuperAdminOverviewViewModel
            {
                TotalCompanies = totalCompanies,
                ActiveCompanies = activeCompanies,
                InactiveCompanies = totalCompanies - activeCompanies,
                TotalUsers = await _db.Users.CountAsync(),
                ModuleAdoption = moduleAdoption,
                RecentCompanies = recentCompanies,
                BomaProperties = await _bomaDb.Properties.CountAsync(),
                BomaUnits = await allUnits.CountAsync(),
                OccupiedBomaUnits = await allUnits.CountAsync(unit => unit.Status == UnitStatus.Occupied),
                ActiveBomaLeases = await _bomaDb.Leases.CountAsync(lease => lease.IsActive),
                BomaOutstandingBalance = await _bomaDb.Invoices.AsNoTracking()
                    .Where(invoice => invoice.Status != InvoiceStatus.Void && invoice.TotalAmount > invoice.AmountPaid)
                    .SumAsync(invoice => invoice.TotalAmount - invoice.AmountPaid),
                BomaCollectionsThisMonth = await _bomaDb.Payments.AsNoTracking()
                    .Where(payment => payment.Status == PaymentStatus.Posted &&
                        payment.ReceivedDate >= monthStart && payment.ReceivedDate < nextMonth)
                    .SumAsync(payment => payment.Amount),
                SmsUnits = await _db.SmsAccounts.AsNoTracking()
                    .SumAsync(account => (decimal?)account.UnitBalance) ?? 0,
                SmsMessagesThisMonth = await _db.SmsMessages.AsNoTracking()
                    .CountAsync(message => message.CreatedAtUtc >= monthStart)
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
        public decimal SmsUnits { get; set; }
        public int SmsMessagesThisMonth { get; set; }
        public List<ModuleAdoptionItem> ModuleAdoption { get; set; } = new();
        public List<RecentCompanyItem> RecentCompanies { get; set; } = new();
    }

    public class ModuleAdoptionItem
    {
        public string ModuleName { get; set; } = string.Empty;
        public int CompanyCount { get; set; }
        public int Percentage { get; set; }
    }

    public class RecentCompanyItem
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public int TeamMembers { get; set; }
        public List<string> Modules { get; set; } = new();
    }
}
