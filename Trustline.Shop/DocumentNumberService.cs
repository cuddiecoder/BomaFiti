using Microsoft.EntityFrameworkCore;
using System;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Shop.Models;

namespace Trustline.Shop
{
    public interface IDocumentNumberService
    {
        Task<string> NextAsync(int companyId, DocumentType type, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Issues sequential document numbers in the form QUO-2026-0001.
    ///
    /// THE CONCURRENCY PROBLEM this exists to solve:
    /// Two users issuing an invoice at the same moment must not receive the
    /// same number. Reading the highest existing number and adding one cannot
    /// guarantee that - both read the same value before either writes.
    ///
    /// The fix is to let the database arbitrate. The counter row is selected
    /// FOR UPDATE inside a transaction, which blocks any concurrent caller
    /// until the first commits. The second then reads the already-incremented
    /// value. Slower than an unguarded read, and correct, which for a document
    /// that a tax authority may examine is not a trade-off worth making the
    /// other way.
    /// </summary>
    public class DocumentNumberService : IDocumentNumberService
    {
        private readonly ShopDbContext _db;

        public DocumentNumberService(ShopDbContext db)
        {
            _db = db;
        }

        private static string PrefixFor(DocumentType type) => type switch
        {
            DocumentType.Quotation => "QUO",
            DocumentType.Invoice => "INV",
            DocumentType.DeliveryNote => "DN",
            DocumentType.Receipt => "RCP",
            _ => "DOC"
        };

        public async Task<string> NextAsync(
            int companyId, DocumentType type, CancellationToken cancellationToken = default)
        {
            var year = DateTime.UtcNow.Year;

            // A transaction is opened even though this is one logical
            // operation, because the row lock below only holds for the life of
            // a transaction - without one it would be released immediately and
            // achieve nothing.
            await using var tx = await _db.Database.BeginTransactionAsync(cancellationToken);

            // FOR UPDATE takes a row-level lock. A second caller reaching this
            // line waits here rather than reading a stale value.
            var counter = await _db.DocumentCounters
                .FromSqlRaw(
                    @"SELECT * FROM ""ShopDocumentCounters""
                      WHERE ""CompanyId"" = {0} AND ""Type"" = {1} AND ""Year"" = {2}
                      FOR UPDATE",
                    companyId, (int)type, year)
                .FirstOrDefaultAsync(cancellationToken);

            if (counter == null)
            {
                // First document of this type this year. A concurrent caller
                // could reach here simultaneously, which is why a unique index
                // on (CompanyId, Type, Year) exists - the loser of that race
                // gets a constraint violation rather than a duplicate row, and
                // is retried below.
                counter = new DocumentCounter
                {
                    CompanyId = companyId,
                    Type = type,
                    Year = year,
                    LastNumber = 0
                };
                _db.DocumentCounters.Add(counter);

                try
                {
                    await _db.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateException)
                {
                    // Someone else created it first. Roll back, and let the
                    // caller retry - by which point the row exists and the
                    // normal locked path applies.
                    await tx.RollbackAsync(cancellationToken);
                    return await NextAsync(companyId, type, cancellationToken);
                }
            }

            counter.LastNumber++;
            counter.UpdatedAtUtc = DateTime.UtcNow;

            await _db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);

            return $"{PrefixFor(type)}-{year}-{counter.LastNumber:D4}";
        }
    }
}