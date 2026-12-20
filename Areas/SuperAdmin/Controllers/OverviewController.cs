using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;

namespace BomaFiti.Areas.SuperAdmin.Controllers
{
    [Area("SuperAdmin")]
    [Authorize(Policy = "AreaAccess:console:overview")]
    public class OverviewController : Controller
    {
        private readonly BomaPlatformDbContext _db;
        public OverviewController(BomaPlatformDbContext db)
        {
            _db = db;
        }

        public async Task<IActionResult> Index()
        {
            var landlordCompanies = _db.Companies.Where(company => company.Slug != BomaFiti.Data.Seed.DbSeeder.BomaPlatformCompanySlug);
            var companies = await landlordCompanies.AsNoTracking().Include(company => company.Subscription)
                .OrderByDescending(company => company.CreatedAtUtc)
                .Select(company => new RecentCompanyItem
                {
                    Id = company.Id,
                    Name = company.Name,
                    IsActive = company.IsActive,
                    AccountStatus = company.AccountStatus,
                    AccountStatusReason = company.AccountStatusReason,
                    SubscriptionActive = company.Subscription != null && company.Subscription.IsActive,
                    AutoDisconnected = company.Subscription != null && company.Subscription.AutoDisconnectedAtUtc != null,
                    CreatedAtUtc = company.CreatedAtUtc,
                    TeamMembers = company.Users.Count(user => user.TenantId == null)
                })
                .ToListAsync();
            var companyIds = companies.Select(company => company.Id).ToArray();
            var invoices = await _db.CompanySubscriptionInvoices.AsNoTracking()
                .Where(invoice => companyIds.Contains(invoice.CompanyId)).ToListAsync();
            var invoicesByCompany = invoices.GroupBy(invoice => invoice.CompanyId)
                .ToDictionary(group => group.Key, group => group.ToList());
            foreach (var company in companies)
            {
                invoicesByCompany.TryGetValue(company.Id, out var rows);
                rows ??= new List<CompanySubscriptionInvoice>();
                company.OutstandingSubscriptionBalance = rows.Sum(invoice => Math.Max(0m, invoice.Amount - invoice.AmountPaid));
                company.HasOverdueInvoice = rows.Any(invoice => invoice.Amount > invoice.AmountPaid && invoice.DueAtUtc < DateTime.UtcNow);
                company.HasInvoices = rows.Count > 0;
                company.HasPartialPayment = rows.Any(invoice => invoice.AmountPaid > 0m && invoice.AmountPaid < invoice.Amount);
                company.InvoiceStatus = !company.HasInvoices ? "Not invoiced" : company.HasOverdueInvoice ? "Overdue" :
                    company.OutstandingSubscriptionBalance <= 0m ? "Paid" : company.HasPartialPayment ? "Partially paid" : "Unpaid";
            }

            var activeCompanies = companies.Count(company => company.IsActive && company.AccountStatus == CompanyAccountStatus.Active);
            var suspendedCompanies = companies.Count(company => company.AccountStatus == CompanyAccountStatus.Suspended ||
                (company.AccountStatus != CompanyAccountStatus.Unsubscribed && (!company.IsActive || company.AutoDisconnected)));
            var unsubscribedCompanies = companies.Count(company => company.AccountStatus == CompanyAccountStatus.Unsubscribed);

            var model = new SuperAdminOverviewViewModel
            {
                TotalCompanies = companies.Count,
                ActiveCompanies = activeCompanies,
                InactiveCompanies = companies.Count(company => !company.IsActive || company.AccountStatus != CompanyAccountStatus.Active),
                SuspendedCompanies = suspendedCompanies,
                UnsubscribedCompanies = unsubscribedCompanies,
                PaidCompanies = companies.Count(company => company.InvoiceStatus == "Paid"),
                UnpaidCompanies = companies.Count(company => company.InvoiceStatus == "Unpaid"),
                OverdueCompanies = companies.Count(company => company.InvoiceStatus == "Overdue"),
                PartiallyPaidCompanies = companies.Count(company => company.InvoiceStatus == "Partially paid"),
                NotInvoicedCompanies = companies.Count(company => company.InvoiceStatus == "Not invoiced"),
                TotalUsers = companies.Sum(company => company.TeamMembers),
                RecentCompanies = companies
            };

            return View(model);
        }
    }

    public class SuperAdminOverviewViewModel
    {
        public int TotalCompanies { get; set; }
        public int ActiveCompanies { get; set; }
        public int InactiveCompanies { get; set; }
        public int SuspendedCompanies { get; set; }
        public int UnsubscribedCompanies { get; set; }
        public int PaidCompanies { get; set; }
        public int UnpaidCompanies { get; set; }
        public int OverdueCompanies { get; set; }
        public int PartiallyPaidCompanies { get; set; }
        public int NotInvoicedCompanies { get; set; }
        public int TotalUsers { get; set; }
        public List<RecentCompanyItem> RecentCompanies { get; set; } = new();
    }

    public class RecentCompanyItem
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public CompanyAccountStatus AccountStatus { get; set; }
        public string? AccountStatusReason { get; set; }
        public bool SubscriptionActive { get; set; }
        public bool AutoDisconnected { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public int TeamMembers { get; set; }
        public string InvoiceStatus { get; set; } = "Not invoiced";
        public bool HasInvoices { get; set; }
        public bool HasOverdueInvoice { get; set; }
        public bool HasPartialPayment { get; set; }
        public decimal OutstandingSubscriptionBalance { get; set; }
    }
}
