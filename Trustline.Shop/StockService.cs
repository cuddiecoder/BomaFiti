using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Shop.Models;

namespace Trustline.Shop
{
    public record StockWarning(int ProductId, string ProductName, int Available, int Requested);

    public record StockResult(bool Success, string? Error, IReadOnlyList<StockWarning> Warnings);

    public interface IStockService
    {
        /// <summary>
        /// Takes stock off for a delivered order.
        ///
        /// Applied at DELIVERY rather than invoicing, because the delivery note
        /// is issued when goods physically leave. An invoice can sit unpaid for
        /// weeks with the item still on the shelf, and reversing stock for an
        /// order that was never dispatched is a correction with no real event
        /// behind it.
        /// </summary>
        Task<StockResult> ApplyDeliveryAsync(
            Order order, string? userId, CancellationToken cancellationToken = default);

        /// <summary>
        /// A manual correction - recount, damage, stock received in.
        /// </summary>
        Task<StockResult> AdjustAsync(
            int productId, int change, StockMovementReason reason,
            string? notes, string? userId, CancellationToken cancellationToken = default);

        /// <summary>
        /// How many units are on invoiced-but-undelivered orders.
        ///
        /// The gap this fills: between invoicing and delivery, stock is still
        /// physically present but already promised. Showing only the shelf
        /// count would let the same last unit be sold twice.
        /// </summary>
        Task<Dictionary<int, int>> GetCommittedAsync(
            int companyId, CancellationToken cancellationToken = default);
    }

    public class StockService : IStockService
    {
        private readonly ShopDbContext _db;

        public StockService(ShopDbContext db)
        {
            _db = db;
        }

        public async Task<StockResult> ApplyDeliveryAsync(
            Order order, string? userId, CancellationToken cancellationToken = default)
        {
            var warnings = new List<StockWarning>();

            var productIds = order.Lines
                .Where(l => l.ProductId != null)
                .Select(l => l.ProductId!.Value)
                .Distinct()
                .ToList();

            if (productIds.Count == 0)
            {
                // Every line was a one-off - a specially sourced item or a
                // service line. Nothing to take off.
                return new StockResult(true, null, warnings);
            }

            var products = await _db.Products
                .Where(p => productIds.Contains(p.Id))
                .ToListAsync(cancellationToken);

            foreach (var line in order.Lines.Where(l => l.ProductId != null))
            {
                var product = products.FirstOrDefault(p => p.Id == line.ProductId);

                // Untracked products are skipped rather than driven negative.
                // TrackStock off means the item is made to order or a service,
                // and a stock figure for it would be meaningless.
                if (product == null || !product.TrackStock) continue;

                if (product.StockQuantity < line.Quantity)
                {
                    // Recorded but NOT blocked. Sometimes goods genuinely ship
                    // from a miscount, and refusing the delivery note would
                    // leave the paperwork out of step with reality. Flagged so
                    // it is visible rather than silent.
                    warnings.Add(new StockWarning(
                        product.Id, product.Name, product.StockQuantity, line.Quantity));
                }

                product.StockQuantity -= line.Quantity;
                product.UpdatedAtUtc = DateTime.UtcNow;

                _db.StockMovements.Add(new StockMovement
                {
                    CompanyId = order.CompanyId,
                    ProductId = product.Id,
                    Change = -line.Quantity,
                    QuantityAfter = product.StockQuantity,
                    Reason = StockMovementReason.Delivery,
                    OrderId = order.Id,
                    Reference = order.DeliveryNoteNumber,
                    PerformedByUserId = userId
                });
            }

            await _db.SaveChangesAsync(cancellationToken);

            return new StockResult(true, null, warnings);
        }

        public async Task<StockResult> AdjustAsync(
            int productId, int change, StockMovementReason reason,
            string? notes, string? userId, CancellationToken cancellationToken = default)
        {
            if (change == 0)
            {
                return new StockResult(false, "Enter a quantity to add or remove.",
                    Array.Empty<StockWarning>());
            }

            var product = await _db.Products.FirstOrDefaultAsync(p => p.Id == productId, cancellationToken);

            if (product == null)
            {
                return new StockResult(false, "Product not found.", Array.Empty<StockWarning>());
            }

            if (!product.TrackStock)
            {
                return new StockResult(false,
                    $"{product.Name} does not track stock. Turn tracking on first if you want to count it.",
                    Array.Empty<StockWarning>());
            }

            product.StockQuantity += change;
            product.UpdatedAtUtc = DateTime.UtcNow;

            // Clamped at zero for manual adjustments, unlike deliveries. A
            // delivery going negative reflects something that actually
            // happened; a negative recount is simply a typo.
            if (product.StockQuantity < 0) product.StockQuantity = 0;

            _db.StockMovements.Add(new StockMovement
            {
                CompanyId = product.CompanyId,
                ProductId = product.Id,
                Change = change,
                QuantityAfter = product.StockQuantity,
                Reason = reason,
                Notes = notes,
                PerformedByUserId = userId
            });

            await _db.SaveChangesAsync(cancellationToken);

            return new StockResult(true, null, Array.Empty<StockWarning>());
        }

        public async Task<Dictionary<int, int>> GetCommittedAsync(
            int companyId, CancellationToken cancellationToken = default)
        {
            // Invoiced but not yet delivered. Accepted orders are excluded:
            // acceptance is a commitment to supply, but until an invoice is
            // raised the sale is not firm enough to hold stock against.
            return await _db.OrderLines
                .Where(l => l.ProductId != null
                         && l.Order.CompanyId == companyId
                         && l.Order.Status == OrderStatus.Invoiced)
                .GroupBy(l => l.ProductId!.Value)
                .Select(g => new { ProductId = g.Key, Quantity = g.Sum(l => l.Quantity) })
                .ToDictionaryAsync(x => x.ProductId, x => x.Quantity, cancellationToken);
        }
    }
}