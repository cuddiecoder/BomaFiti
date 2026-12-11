using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Shop;
using Trustline.Shop.Documents;
using Trustline.Shop.Models;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Models.Shop;

namespace BomaFiti.Areas.SuperAdmin.Controllers
{
    /// <summary>
    /// Sales orders: quotations through to receipts.
    ///
    /// THE FLOW THIS IMPLEMENTS is quote-first, not checkout-first. An order
    /// exists from the moment someone asks for a price. Nothing here handles
    /// payment gateways, because payment arrives by bank transfer or M-Pesa
    /// and is recorded manually - which is why a receipt is a document rather
    /// than a callback.
    ///
    /// DOCUMENT NUMBERS ARE ISSUED ONCE. A quotation edited after being sent
    /// keeps its number; reissuing under a new one would leave the customer
    /// holding two documents for one conversation with no way to tell which
    /// supersedes the other.
    /// </summary>
    [Area("SuperAdmin")]
    [Authorize(Policy = "AreaAccess:console:orders")]
    public class OrdersController : Controller
    {
        private readonly ShopDbContext _shop;
        private readonly BomaPlatformDbContext _db;
        private readonly IDocumentNumberService _numbers;
        private readonly IShopDocumentGenerator _documents;
        private readonly BomaFiti.Services.Shop.IShopDocumentMailer _mailer;
        private readonly IStockService _stock;
        private readonly UserManager<ApplicationUser> _userManager;

        public OrdersController(
            ShopDbContext shop,
            BomaPlatformDbContext db,
            IDocumentNumberService numbers,
            IShopDocumentGenerator documents,
            BomaFiti.Services.Shop.IShopDocumentMailer mailer,
            IStockService stock,
            UserManager<ApplicationUser> userManager)
        {
            _shop = shop;
            _db = db;
            _numbers = numbers;
            _documents = documents;
            _mailer = mailer;
            _stock = stock;
            _userManager = userManager;
        }

        private async Task<int> GetShopCompanyIdAsync()
        {
            var company = await _db.Companies
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Slug == BomaFiti.Data.Seed.DbSeeder.BomaPlatformCompanySlug);

            return company?.Id ?? 0;
        }

        // ==================== LIST ====================

        public async Task<IActionResult> Index(OrderStatus? status, string? search)
        {
            var companyId = await GetShopCompanyIdAsync();

            var query = _shop.Orders
                .Include(o => o.Customer)
                .Where(o => o.CompanyId == companyId);

            if (status != null)
            {
                query = query.Where(o => o.Status == status);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(o =>
                    o.Customer.Name.Contains(term) ||
                    (o.Customer.Organisation != null && o.Customer.Organisation.Contains(term)) ||
                    (o.QuotationNumber != null && o.QuotationNumber.Contains(term)) ||
                    (o.InvoiceNumber != null && o.InvoiceNumber.Contains(term)));
            }

            var orders = await query
                .OrderByDescending(o => o.CreatedAtUtc)
                .Take(200)
                .ToListAsync();

            ViewBag.Status = status;
            ViewBag.Search = search;

            // Outstanding money is the figure this page exists to surface.
            // Anything invoiced or delivered but not settled is cash owed.
            var open = await _shop.Orders
                .Where(o => o.CompanyId == companyId
                         && (o.Status == OrderStatus.Invoiced || o.Status == OrderStatus.Delivered))
                .ToListAsync();

            ViewBag.OutstandingTotal = open.Sum(o => o.TotalIncVat - o.AmountPaid);
            ViewBag.OutstandingCount = open.Count;

            ViewBag.QuotedCount = await _shop.Orders
                .CountAsync(o => o.CompanyId == companyId && o.Status == OrderStatus.Quoted);

            // Surfaced because a lapsed quotation looks identical to a live one
            // in a list, and the difference matters when someone calls to accept.
            ViewBag.ExpiredCount = orders.Count(o => o.IsQuotationExpired);
            ViewBag.ExpiringSoonCount = orders.Count(o => o.IsQuotationExpiringSoon);

            return View(orders);
        }

        // ==================== CREATE / EDIT ====================

        [HttpGet]
        public async Task<IActionResult> Create(bool service = false)
        {
            var companyId = await GetShopCompanyIdAsync();

            return View("Edit", new OrderEditViewModel
            {
                Lines = new List<OrderLineInput> { new() { IsService = service } },
                Customers = await LoadCustomersAsync(companyId),
                Products = await LoadProductsAsync(companyId)
            });
        }

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var companyId = await GetShopCompanyIdAsync();

            var order = await _shop.Orders
                .Include(o => o.Lines)
                .FirstOrDefaultAsync(o => o.Id == id && o.CompanyId == companyId);

            if (order == null) return NotFound();

            return View(new OrderEditViewModel
            {
                Id = order.Id,
                CustomerId = order.CustomerId,
                Status = order.Status,
                QuotationNumber = order.QuotationNumber,
                InvoiceNumber = order.InvoiceNumber,
                DeliveryNoteNumber = order.DeliveryNoteNumber,
                IsPricingLocked = order.IsPricingLocked,
                DeliveryCharge = order.DeliveryCharge,
                DiscountAmount = order.DiscountAmount,
                Notes = order.Notes,
                InternalNotes = order.InternalNotes,
                DeliveryAddressLine1 = order.DeliveryAddressLine1,
                DeliveryAddressLine2 = order.DeliveryAddressLine2,
                DeliveryCity = order.DeliveryCity,
                DeliveryContactName = order.DeliveryContactName,
                DeliveryContactPhone = order.DeliveryContactPhone,
                Lines = order.Lines.OrderBy(l => l.SortOrder).Select(l => new OrderLineInput
                {
                    Id = l.Id,
                    ProductId = l.ProductId,
                    Description = l.Description,
                    Sku = l.Sku,
                    IsService = l.IsService,
                    Unit = l.Unit,
                    Details = l.Details,
                    Quantity = l.Quantity,
                    UnitPriceExVat = l.UnitPriceExVat,
                    VatRate = l.VatRate
                }).ToList(),
                Customers = await LoadCustomersAsync(companyId),
                Products = await LoadProductsAsync(companyId)
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(OrderEditViewModel model)
        {
            var companyId = await GetShopCompanyIdAsync();

            model.Customers = await LoadCustomersAsync(companyId);
            model.Products = await LoadProductsAsync(companyId);

            Order order;

            if (model.Id == 0)
            {
                order = new Order
                {
                    CompanyId = companyId,
                    CustomerId = model.CustomerId,
                    Status = OrderStatus.Draft,
                    CreatedByUserId = (await _userManager.GetUserAsync(User))?.Id
                };
                _shop.Orders.Add(order);
            }
            else
            {
                order = await _shop.Orders
                    .Include(o => o.Lines)
                    .FirstOrDefaultAsync(o => o.Id == model.Id && o.CompanyId == companyId)
                    ?? throw new InvalidOperationException("Order not found.");
            }

            model.IsPricingLocked = order.IsPricingLocked;

            // ---------- LOCKED: only the non-priced fields are applied ----------
            //
            // Enforced server-side rather than trusted to a disabled form
            // field. The client is holding an invoice PDF stating these
            // figures; a crafted post must not be able to change them behind
            // that document.
            if (order.IsPricingLocked)
            {
                if (!ModelState.IsValid)
                {
                    model.Lines = order.Lines.OrderBy(l => l.SortOrder).Select(l => new OrderLineInput
                    {
                        Id = l.Id,
                        ProductId = l.ProductId,
                        Description = l.Description,
                        Sku = l.Sku,
                        IsService = l.IsService,
                        Unit = l.Unit,
                        Details = l.Details,
                        Quantity = l.Quantity,
                        UnitPriceExVat = l.UnitPriceExVat,
                        VatRate = l.VatRate
                    }).ToList();
                    return View(model);
                }

                order.DeliveryAddressLine1 = model.DeliveryAddressLine1?.Trim();
                order.DeliveryAddressLine2 = model.DeliveryAddressLine2?.Trim();
                order.DeliveryCity = model.DeliveryCity?.Trim();
                order.DeliveryContactName = model.DeliveryContactName?.Trim();
                order.DeliveryContactPhone = model.DeliveryContactPhone?.Trim();
                order.InternalNotes = model.InternalNotes?.Trim();
                order.DeliveryCharge = order.IsServicesOnly ? 0m : model.DeliveryCharge;
                OrderCalculator.Recalculate(order);
                order.UpdatedAtUtc = DateTime.UtcNow;

                await _shop.SaveChangesAsync();

                TempData["StatusMessage"] =
                    $"Delivery details and shipping fee updated. Invoice {order.InvoiceNumber} totals were recalculated; " +
                    "download or email the updated invoice to the customer.";

                return RedirectToAction(nameof(Detail), new { id = order.Id });
            }

            // ---------- UNLOCKED: full edit ----------

            model.Lines = model.Lines?
                .Where(l => !string.IsNullOrWhiteSpace(l.Description))
                .ToList() ?? new List<OrderLineInput>();

            if (model.Lines.Count == 0)
            {
                ModelState.AddModelError(string.Empty, "Add at least one line before saving.");
                return View(model);
            }

            if (!ModelState.IsValid) return View(model);

            if (model.Id != 0)
            {
                _shop.OrderLines.RemoveRange(order.Lines);
                order.Lines.Clear();
                order.UpdatedAtUtc = DateTime.UtcNow;
            }

            order.CustomerId = model.CustomerId;
            // A services-only order has nothing to deliver, so any delivery
            // charge is dropped here. The server decides, not the browser.
            var filled = model.Lines.Where(l => !string.IsNullOrWhiteSpace(l.Description)).ToList();
            var servicesOnly = filled.Count > 0 && filled.All(l => l.IsService);
            order.DeliveryCharge = servicesOnly ? 0m : model.DeliveryCharge;
            order.DiscountAmount = model.DiscountAmount;
            order.Notes = model.Notes?.Trim();
            order.InternalNotes = model.InternalNotes?.Trim();
            order.DeliveryAddressLine1 = model.DeliveryAddressLine1?.Trim();
            order.DeliveryAddressLine2 = model.DeliveryAddressLine2?.Trim();
            order.DeliveryCity = model.DeliveryCity?.Trim();
            order.DeliveryContactName = model.DeliveryContactName?.Trim();
            order.DeliveryContactPhone = model.DeliveryContactPhone?.Trim();

            var sortOrder = 0;
            foreach (var input in model.Lines)
            {
                order.Lines.Add(new OrderLine
                {
                    // A service is never tied to a catalogue product or SKU,
                    // whatever the form posted.
                    ProductId = input.IsService ? null : input.ProductId,
                    Description = input.Description.Trim(),
                    Sku = input.IsService ? null : input.Sku?.Trim(),
                    IsService = input.IsService,
                    Unit = input.IsService ? input.Unit?.Trim() : null,
                    Details = input.IsService ? input.Details?.Trim() : null,
                    Quantity = input.Quantity,
                    UnitPriceExVat = input.UnitPriceExVat,
                    VatRate = input.VatRate,
                    SortOrder = sortOrder++
                });
            }

            OrderCalculator.Recalculate(order);

            await _shop.SaveChangesAsync();

            TempData["StatusMessage"] = model.Id == 0
                ? "Order created. Issue a quotation when you are ready."
                : "Order updated.";

            return RedirectToAction(nameof(Detail), new { id = order.Id });
        }

        // ==================== DETAIL ====================

        public async Task<IActionResult> Detail(int id)
        {
            var companyId = await GetShopCompanyIdAsync();

            var order = await _shop.Orders
                .Include(o => o.Customer)
                .Include(o => o.Lines)
                .Include(o => o.Payments)
                .FirstOrDefaultAsync(o => o.Id == id && o.CompanyId == companyId);

            if (order == null) return NotFound();

            return View(order);
        }

        // ==================== DOCUMENT ISSUING ====================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> IssueQuotation(int id, int validForDays = 30)
        {
            var companyId = await GetShopCompanyIdAsync();
            var order = await LoadOrderAsync(id, companyId);
            if (order == null) return NotFound();

            // Issued once. A quotation edited after sending keeps its number,
            // so the customer's copy and ours stay the same document.
            if (string.IsNullOrWhiteSpace(order.QuotationNumber))
            {
                order.QuotationNumber = await _numbers.NextAsync(companyId, DocumentType.Quotation);
                order.QuotedAtUtc = DateTime.UtcNow;
                order.QuotationValidUntilUtc = DateTime.UtcNow.AddDays(validForDays);
            }

            if (order.Status == OrderStatus.Draft)
            {
                order.Status = OrderStatus.Quoted;
            }

            await _shop.SaveChangesAsync();

            TempData["StatusMessage"] = $"Quotation {order.QuotationNumber} issued.";
            return RedirectToAction(nameof(Detail), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MarkAccepted(int id)
        {
            var companyId = await GetShopCompanyIdAsync();
            var order = await LoadOrderAsync(id, companyId);
            if (order == null) return NotFound();

            order.Status = OrderStatus.Accepted;
            await _shop.SaveChangesAsync();

            TempData["StatusMessage"] = "Marked as accepted. You can now issue an invoice.";
            return RedirectToAction(nameof(Detail), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> IssueInvoice(int id, int paymentTermDays = 30)
        {
            var companyId = await GetShopCompanyIdAsync();
            var order = await LoadOrderAsync(id, companyId);
            if (order == null) return NotFound();

            if (string.IsNullOrWhiteSpace(order.InvoiceNumber))
            {
                order.InvoiceNumber = await _numbers.NextAsync(companyId, DocumentType.Invoice);
                order.InvoicedAtUtc = DateTime.UtcNow;
                order.PaymentDueUtc = DateTime.UtcNow.AddDays(paymentTermDays);
            }

            if (order.Status is OrderStatus.Draft or OrderStatus.Quoted or OrderStatus.Accepted)
            {
                order.Status = OrderStatus.Invoiced;
            }

            await _shop.SaveChangesAsync();

            TempData["StatusMessage"] = $"Invoice {order.InvoiceNumber} issued.";
            return RedirectToAction(nameof(Detail), new { id });
        }
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> IssueDeliveryNote(int id, CancellationToken cancellationToken)
        {
            var companyId = await GetShopCompanyIdAsync();
            var order = await LoadOrderAsync(id, companyId);
            if (order == null) return NotFound();

            if (order.IsServicesOnly)
            {
                TempData["StatusMessage"] =
                    "This order has services only, so there is nothing to deliver. Record payment against the invoice instead.";
                TempData["MailFailed"] = true;
                return RedirectToAction(nameof(Detail), new { id });
            }

            // Stock only moves the FIRST time a delivery note is issued.
            // Reissuing - to reprint, or after correcting an address - must not
            // take the goods off a second time, and the number already existing
            // is the reliable signal that dispatch has happened once.
            var firstIssue = string.IsNullOrWhiteSpace(order.DeliveryNoteNumber);

            if (firstIssue)
            {
                order.DeliveryNoteNumber = await _numbers.NextAsync(
                    companyId, DocumentType.DeliveryNote, cancellationToken);
                order.DeliveredAtUtc = DateTime.UtcNow;
            }

            if (order.Status == OrderStatus.Invoiced)
            {
                order.Status = OrderStatus.Delivered;
            }

            await _shop.SaveChangesAsync(cancellationToken);

            var message = $"Delivery note {order.DeliveryNoteNumber} issued.";

            if (firstIssue)
            {
                var user = await _userManager.GetUserAsync(User);
                var stockResult = await _stock.ApplyDeliveryAsync(order, user?.Id, cancellationToken);

                if (stockResult.Warnings.Any())
                {
                    // Shipping more than the recorded count is allowed - it
                    // sometimes genuinely happens - but never silently. A stock
                    // figure that has gone negative needs a recount, and nobody
                    // will know to do one if the system says nothing.
                    var detail = string.Join("; ", stockResult.Warnings.Select(w =>
                        $"{w.ProductName} (had {w.Available}, dispatched {w.Requested})"));

                    message += $" Stock went negative on: {detail}. Worth a recount.";
                    TempData["MailFailed"] = true;
                }
                else
                {
                    message += " Stock updated.";
                }
            }

            TempData["StatusMessage"] = message;
            return RedirectToAction(nameof(Detail), new { id });
        }

        // ==================== PAYMENTS ====================

        [HttpGet]
        public async Task<IActionResult> RecordPayment(int id)
        {
            var companyId = await GetShopCompanyIdAsync();
            var order = await LoadOrderAsync(id, companyId);
            if (order == null) return NotFound();

            return View(new RecordPaymentViewModel
            {
                OrderId = order.Id,
                OrderReference = order.InvoiceNumber ?? order.QuotationNumber ?? $"Order #{order.Id}",
                BalanceDue = order.BalanceDue,
                Amount = order.BalanceDue
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RecordPayment(RecordPaymentViewModel model)
        {
            var companyId = await GetShopCompanyIdAsync();
            var order = await LoadOrderAsync(model.OrderId, companyId);
            if (order == null) return NotFound();

            model.OrderReference = order.InvoiceNumber ?? $"Order #{order.Id}";
            model.BalanceDue = order.BalanceDue;

            if (!ModelState.IsValid) return View(model);

            // Overpayment is refused rather than absorbed. It almost always
            // means a typo, and silently accepting it would leave the ledger
            // showing money the business does not have.
            if (model.Amount > order.BalanceDue)
            {
                ModelState.AddModelError(nameof(model.Amount),
                    $"That is more than the balance due of KSh {order.BalanceDue:N2}.");
                return View(model);
            }

            var user = await _userManager.GetUserAsync(User);

            // A receipt per payment, not per order. A deposit and a balance are
            // two events, and the customer needs proof of each.
            var receiptNumber = await _numbers.NextAsync(companyId, DocumentType.Receipt);

            var payment = new OrderPayment
            {
                OrderId = order.Id,
                Amount = model.Amount,
                Method = model.Method.Trim(),
                Reference = model.Reference?.Trim(),
                ReceiptNumber = receiptNumber,
                ReceivedAtUtc = DateTime.SpecifyKind(model.ReceivedAt, DateTimeKind.Utc),
                RecordedByUserId = user?.Id,
                Notes = model.Notes?.Trim()
            };

            _shop.OrderPayments.Add(payment);

            order.AmountPaid += model.Amount;
            order.ReceiptNumber = receiptNumber;

            if (order.AmountPaid >= order.TotalIncVat)
            {
                order.Status = OrderStatus.Paid;
                order.PaidAtUtc = DateTime.UtcNow;
            }

            await _shop.SaveChangesAsync();

            TempData["StatusMessage"] =
                $"Recorded KSh {model.Amount:N2}. Receipt {receiptNumber} issued.";

            return RedirectToAction(nameof(Detail), new { id = order.Id });
        }

        // ==================== PDF DOWNLOADS ====================

        public async Task<IActionResult> Document(int id, DocumentType type, int? paymentId = null)
        {
            var companyId = await GetShopCompanyIdAsync();

            var order = await _shop.Orders
                .Include(o => o.Customer)
                .Include(o => o.Lines)
                .Include(o => o.Payments)
                .FirstOrDefaultAsync(o => o.Id == id && o.CompanyId == companyId);

            if (order == null) return NotFound();

            OrderPayment? payment = null;

            if (type == DocumentType.Receipt)
            {
                // A specific payment when asked for, otherwise the most recent -
                // which is what someone clicking "receipt" on the order almost
                // always means.
                payment = paymentId != null
                    ? order.Payments.FirstOrDefault(p => p.Id == paymentId)
                    : order.Payments.OrderByDescending(p => p.ReceivedAtUtc).FirstOrDefault();

                if (payment == null)
                {
                    TempData["StatusMessage"] = "No payment has been recorded for this order yet.";
                    return RedirectToAction(nameof(Detail), new { id });
                }
            }

            var pdf = _documents.Generate(order, type, payment);

            var number = type switch
            {
                DocumentType.Quotation => order.QuotationNumber,
                DocumentType.Invoice => order.InvoiceNumber,
                DocumentType.DeliveryNote => order.DeliveryNoteNumber,
                DocumentType.Receipt => payment?.ReceiptNumber,
                _ => null
            } ?? $"draft-{order.Id}";

            // Inline rather than an attachment, so the browser previews it.
            // Checking a document before sending it to a client is the normal
            // case; forcing a download every time gets tedious quickly.
            return File(pdf, "application/pdf", $"{number}.pdf");
        }

        // ==================== CUSTOMERS ====================

        public async Task<IActionResult> Customers(string? search)
        {
            var companyId = await GetShopCompanyIdAsync();

            var query = _shop.Customers.Where(c => c.CompanyId == companyId && c.IsActive);

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(c => c.Name.Contains(term)
                                      || (c.Organisation != null && c.Organisation.Contains(term))
                                      || c.Email.Contains(term));
            }

            var customers = await query
                .Select(c => new CustomerViewModel
                {
                    Id = c.Id,
                    Name = c.Name,
                    Organisation = c.Organisation,
                    Email = c.Email,
                    Phone = c.Phone,
                    KraPin = c.KraPin,
                    City = c.City,
                    OrderCount = c.Orders.Count
                })
                .OrderBy(c => c.Name)
                .Take(200)
                .ToListAsync();

            ViewBag.Search = search;
            return View(customers);
        }

        [HttpGet]
        public IActionResult CreateCustomer() => View("EditCustomer", new CustomerViewModel());

        [HttpGet]
        public async Task<IActionResult> EditCustomer(int id)
        {
            var companyId = await GetShopCompanyIdAsync();

            var customer = await _shop.Customers
                .FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == companyId);

            if (customer == null) return NotFound();

            return View(new CustomerViewModel
            {
                Id = customer.Id,
                Name = customer.Name,
                Organisation = customer.Organisation,
                Email = customer.Email,
                Phone = customer.Phone,
                KraPin = customer.KraPin,
                AddressLine1 = customer.AddressLine1,
                AddressLine2 = customer.AddressLine2,
                City = customer.City,
                Country = customer.Country,
                Notes = customer.Notes
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditCustomer(CustomerViewModel model)
        {
            var companyId = await GetShopCompanyIdAsync();

            if (!ModelState.IsValid) return View(model);

            Customer customer;

            if (model.Id == 0)
            {
                customer = new Customer { CompanyId = companyId };
                _shop.Customers.Add(customer);
            }
            else
            {
                customer = await _shop.Customers
                    .FirstOrDefaultAsync(c => c.Id == model.Id && c.CompanyId == companyId)
                    ?? throw new InvalidOperationException("Customer not found.");
            }

            customer.Name = model.Name.Trim();
            customer.Organisation = model.Organisation?.Trim();
            customer.Email = model.Email.Trim();
            customer.Phone = model.Phone?.Trim();
            customer.KraPin = model.KraPin?.Trim();
            customer.AddressLine1 = model.AddressLine1?.Trim();
            customer.AddressLine2 = model.AddressLine2?.Trim();
            customer.City = model.City?.Trim();
            customer.Country = model.Country?.Trim();
            customer.Notes = model.Notes?.Trim();

            await _shop.SaveChangesAsync();

            TempData["StatusMessage"] = $"Saved {customer.Name}.";
            return RedirectToAction(nameof(Customers));
        }

        /// <summary>
        /// Emails a document to the customer with the PDF attached.
        ///
        /// A failed send does not roll anything back - the document remains
        /// issued and downloadable, and the operator can attach it to an email
        /// manually. Treating a mail failure as a reason to un-issue a numbered
        /// document would leave a gap in a sequence an accountant reconciles.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EmailDocument(
            int id, DocumentType type, int? paymentId = null, string? note = null,
            CancellationToken cancellationToken = default)
        {
            var companyId = await GetShopCompanyIdAsync();

            var order = await _shop.Orders
                .Include(o => o.Customer)
                .Include(o => o.Lines)
                .Include(o => o.Payments)
                .FirstOrDefaultAsync(o => o.Id == id && o.CompanyId == companyId, cancellationToken);

            if (order == null) return NotFound();

            OrderPayment? payment = null;

            if (type == DocumentType.Receipt)
            {
                payment = paymentId != null
                    ? order.Payments.FirstOrDefault(p => p.Id == paymentId)
                    : order.Payments.OrderByDescending(p => p.ReceivedAtUtc).FirstOrDefault();
            }

            var result = await _mailer.SendAsync(order, type, payment, note, cancellationToken);

            TempData["StatusMessage"] = result.Success
                ? $"Sent to {order.Customer.Email}."
                : $"Could not send: {result.Error}";

            TempData["MailFailed"] = !result.Success;

            return RedirectToAction(nameof(Detail), new { id });
        }

        // ==================== HELPERS ====================

        private async Task<Order?> LoadOrderAsync(int id, int companyId) =>
            await _shop.Orders
                .Include(o => o.Lines)
                .Include(o => o.Payments)
                .FirstOrDefaultAsync(o => o.Id == id && o.CompanyId == companyId);

        private async Task<List<Customer>> LoadCustomersAsync(int companyId) =>
            await _shop.Customers
                .Where(c => c.CompanyId == companyId && c.IsActive)
                .OrderBy(c => c.Name)
                .ToListAsync();

        private async Task<List<Product>> LoadProductsAsync(int companyId) =>
            await _shop.Products
                .Where(p => p.CompanyId == companyId && p.IsActive)
                .OrderBy(p => p.Name)
                .ToListAsync();
        /// <summary>
        /// Pushes a quotation's validity date forward.
        ///
        /// Extending rather than reissuing keeps the same document number, so
        /// the client is not left holding two quotations for one conversation
        /// with no way to tell which supersedes the other. The date is moved
        /// from TODAY, not from the old expiry - a quote extended a month after
        /// lapsing should be valid for thirty days from now, not thirty days
        /// from a date already passed.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ExtendQuotation(int id, int days = 30)
        {
            var companyId = await GetShopCompanyIdAsync();
            var order = await LoadOrderAsync(id, companyId);
            if (order == null) return NotFound();

            if (string.IsNullOrWhiteSpace(order.QuotationNumber))
            {
                TempData["StatusMessage"] = "No quotation has been issued for this order yet.";
                TempData["MailFailed"] = true;
                return RedirectToAction(nameof(Detail), new { id });
            }

            order.QuotationValidUntilUtc = DateTime.UtcNow.AddDays(days);
            order.UpdatedAtUtc = DateTime.UtcNow;

            await _shop.SaveChangesAsync();

            TempData["StatusMessage"] =
                $"Quotation {order.QuotationNumber} now valid until " +
                $"{order.QuotationValidUntilUtc:dd MMM yyyy}. Resend it so the client has the new date.";

            return RedirectToAction(nameof(Detail), new { id });
        }

        /// <summary>
        /// Cancels an order, optionally creating a replacement carrying the
        /// same lines.
        ///
        /// The cancelled order is NOT deleted. Its document numbers were
        /// issued, and a gap in a sequence an accountant reconciles is worse
        /// than a cancelled entry they can see and understand.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CancelOrder(int id, string? reason, bool reissue = false)
        {
            var companyId = await GetShopCompanyIdAsync();

            var order = await _shop.Orders
                .Include(o => o.Lines)
                .Include(o => o.Payments)
                .FirstOrDefaultAsync(o => o.Id == id && o.CompanyId == companyId);

            if (order == null) return NotFound();

            if (string.IsNullOrWhiteSpace(reason))
            {
                TempData["StatusMessage"] = "A reason is required when cancelling an order.";
                TempData["MailFailed"] = true;
                return RedirectToAction(nameof(Detail), new { id });
            }

            // Payments are refused rather than silently orphaned. Money that
            // has been received and receipted cannot be made to un-happen by
            // changing a status - that needs a refund, which is a different
            // conversation and a different document.
            if (order.Payments.Any())
            {
                TempData["StatusMessage"] =
                    "This order has recorded payments and cannot be cancelled. " +
                    "Refund the payment first if the sale is not going ahead.";
                TempData["MailFailed"] = true;
                return RedirectToAction(nameof(Detail), new { id });
            }

            var user = await _userManager.GetUserAsync(User);

            order.Status = OrderStatus.Cancelled;
            order.CancellationReason = reason.Trim();
            order.CancelledAtUtc = DateTime.UtcNow;
            order.CancelledByUserId = user?.Id;
            order.UpdatedAtUtc = DateTime.UtcNow;

            if (!reissue)
            {
                await _shop.SaveChangesAsync();
                TempData["StatusMessage"] = "Order cancelled.";
                return RedirectToAction(nameof(Detail), new { id });
            }

            // The replacement copies the lines but NOT the document numbers.
            // Reusing a number would put two different documents into
            // circulation claiming to be the same one.
            var replacement = new Order
            {
                CompanyId = companyId,
                CustomerId = order.CustomerId,
                Status = OrderStatus.Draft,
                SupersedesOrderId = order.Id,
                DeliveryCharge = order.DeliveryCharge,
                DiscountAmount = order.DiscountAmount,
                Notes = order.Notes,
                InternalNotes =
                    $"Replaces order #{order.Id} ({order.InvoiceNumber ?? order.QuotationNumber}). " +
                    $"Reason: {reason.Trim()}" +
                    (string.IsNullOrWhiteSpace(order.InternalNotes) ? "" : $"\n\n{order.InternalNotes}"),
                DeliveryAddressLine1 = order.DeliveryAddressLine1,
                DeliveryAddressLine2 = order.DeliveryAddressLine2,
                DeliveryCity = order.DeliveryCity,
                DeliveryContactName = order.DeliveryContactName,
                DeliveryContactPhone = order.DeliveryContactPhone,
                CreatedByUserId = user?.Id
            };

            foreach (var line in order.Lines.OrderBy(l => l.SortOrder))
            {
                replacement.Lines.Add(new OrderLine
                {
                    ProductId = line.ProductId,
                    Description = line.Description,
                    Sku = line.Sku,
                    IsService = line.IsService,
                    Unit = line.Unit,
                    Details = line.Details,
                    Quantity = line.Quantity,
                    UnitPriceExVat = line.UnitPriceExVat,
                    VatRate = line.VatRate,
                    SortOrder = line.SortOrder
                });
            }

            OrderCalculator.Recalculate(replacement);

            _shop.Orders.Add(replacement);
            await _shop.SaveChangesAsync();

            order.SupersededByOrderId = replacement.Id;
            await _shop.SaveChangesAsync();

            TempData["StatusMessage"] =
                $"Order #{order.Id} cancelled. A replacement has been created — " +
                "edit the figures, then issue fresh documents.";

            return RedirectToAction(nameof(Edit), new { id = replacement.Id });
        }
    }
}
