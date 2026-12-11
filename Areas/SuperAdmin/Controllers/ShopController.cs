using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Shop;
using Trustline.Shop.Models;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Models.Shop;
using BomaFiti.Services.Shop;

namespace BomaFiti.Areas.SuperAdmin.Controllers
{
    /// <summary>
    /// Shop catalogue administration.
    ///
    /// SuperAdmin only for now, because the shop belongs to Trustline. When it
    /// becomes a tenant module this moves to a Communications-style policy and
    /// CompanyId comes from ICurrentCompanyContext rather than being resolved
    /// to Trustline - which is precisely why CompanyId is on the entities from
    /// the outset rather than added later.
    /// </summary>
    [Area("SuperAdmin")]
    [Authorize(Policy = "AreaAccess:console:shop")]
    public class ShopController : Controller
    {
        private readonly ShopDbContext _shop;
        private readonly BomaPlatformDbContext _db;
        private readonly IProductImageService _images;
        private readonly IStockService _stock;

        public ShopController(
            ShopDbContext shop,
            BomaPlatformDbContext db,
            IProductImageService images,
            IStockService stock)
        {
            _shop = shop;
            _db = db;
            _images = images;
            _stock = stock;
        }

        /// <summary>
        /// The company that owns the catalogue.
        ///
        /// Resolved from the seeded slug rather than hardcoded to an id,
        /// because ids differ between a development database and a production
        /// one, whereas the slug is guaranteed stable by the seeder.
        ///
        /// This is the single place that will change when the shop becomes a
        /// tenant module - everything else already carries CompanyId through.
        /// </summary>
        private async Task<int> GetShopCompanyIdAsync()
        {
            var company = await _db.Companies
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Slug == BomaFiti.Data.Seed.DbSeeder.BomaPlatformCompanySlug);

            return company?.Id ?? 0;
        }

        // ==================== PRODUCTS ====================

        public async Task<IActionResult> Index(string? search, int? categoryId)
        {
            var companyId = await GetShopCompanyIdAsync();

            var query = _shop.Products
                .Where(p => p.CompanyId == companyId);

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = $"%{search.Trim()}%";
                query = query.Where(p => EF.Functions.ILike(p.Name, term)
                                      || (p.Sku != null && EF.Functions.ILike(p.Sku, term)));
            }

            if (categoryId != null)
            {
                query = query.Where(p => p.CategoryId == categoryId);
            }

            var products = await query
                .Include(p => p.Category)
                .Include(p => p.Images)
                .OrderByDescending(p => p.CreatedAtUtc)
                .Take(200)
                .ToListAsync();

            ViewBag.Categories = await _shop.Categories
                .Where(c => c.CompanyId == companyId)
                .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
                .ToListAsync();

            ViewBag.Search = search;
            ViewBag.SelectedCategoryId = categoryId;

            ViewBag.TotalProducts = await _shop.Products.CountAsync(p => p.CompanyId == companyId);
            ViewBag.ActiveProducts = await _shop.Products
                .CountAsync(p => p.CompanyId == companyId && p.IsActive);

            // Surfaced because it is the number that costs money when wrong -
            // a product showing as available that cannot be shipped.
            ViewBag.OutOfStock = await _shop.Products
                .CountAsync(p => p.CompanyId == companyId
                              && p.IsActive && p.TrackStock
                              && !p.AllowBackorder && p.StockQuantity <= 0);
            // How many units are already promised on invoiced-but-undelivered
            // orders. Without this, the last unit of something can be sold
            // twice - it is physically on the shelf right up until dispatch.
            ViewBag.Committed = await _stock.GetCommittedAsync(companyId);

            return View(products);
        }

        [HttpGet]
        public async Task<IActionResult> CreateProduct()
        {
            var companyId = await GetShopCompanyIdAsync();

            return View(new ProductViewModel
            {
                AvailableCategories = await LoadCategoriesAsync(companyId)
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateProduct(ProductViewModel model)
        {
            var companyId = await GetShopCompanyIdAsync();
            model.AvailableCategories = await LoadCategoriesAsync(companyId);

            if (!ModelState.IsValid) return View(model);

            // A blank slug is generated from the name; a supplied one is
            // still checked for collisions, since two products cannot share
            // a URL.
            var slug = string.IsNullOrWhiteSpace(model.Slug)
                ? SlugGenerator.GenerateUnique(model.Name,
                    s => _shop.Products.Any(p => p.CompanyId == companyId && p.Slug == s))
                : model.Slug.Trim();

            if (_shop.Products.Any(p => p.CompanyId == companyId && p.Slug == slug))
            {
                ModelState.AddModelError(nameof(model.Slug), "That URL slug is already in use.");
                return View(model);
            }

            var product = new Product
            {
                CompanyId = companyId,
                CategoryId = model.CategoryId,
                Name = model.Name.Trim(),
                Slug = slug,
                ShortDescription = model.ShortDescription?.Trim(),
                Description = model.Description?.Trim(),
                Sku = model.Sku?.Trim(),
                Price = model.Price,
                CompareAtPrice = model.CompareAtPrice,
                TrackStock = model.TrackStock,
                StockQuantity = model.StockQuantity,
                AllowBackorder = model.AllowBackorder,
                IsActive = model.IsActive,
                IsFeatured = model.IsFeatured,
                WeightKg = model.WeightKg
            };

            _shop.Products.Add(product);
            await _shop.SaveChangesAsync();

            TempData["StatusMessage"] = $"Created '{product.Name}'. Add images next.";

            // Straight to edit rather than back to the list, because a product
            // without images is not ready to sell and this is where they are
            // added.
            return RedirectToAction(nameof(EditProduct), new { id = product.Id });
        }

        [HttpGet]
        public async Task<IActionResult> EditProduct(int id)
        {
            var companyId = await GetShopCompanyIdAsync();

            var product = await _shop.Products
                .Include(p => p.Images)
                .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId);

            if (product == null) return NotFound();

            return View(new ProductViewModel
            {
                Id = product.Id,
                CategoryId = product.CategoryId,
                Name = product.Name,
                Slug = product.Slug,
                ShortDescription = product.ShortDescription,
                Description = product.Description,
                Sku = product.Sku,
                Price = product.Price,
                CompareAtPrice = product.CompareAtPrice,
                TrackStock = product.TrackStock,
                StockQuantity = product.StockQuantity,
                AllowBackorder = product.AllowBackorder,
                IsActive = product.IsActive,
                IsFeatured = product.IsFeatured,
                WeightKg = product.WeightKg,
                AvailableCategories = await LoadCategoriesAsync(companyId),
                Images = product.Images.OrderBy(i => i.SortOrder).ToList()
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditProduct(ProductViewModel model)
        {
            var companyId = await GetShopCompanyIdAsync();

            var product = await _shop.Products
                .Include(p => p.Images)
                .FirstOrDefaultAsync(p => p.Id == model.Id && p.CompanyId == companyId);

            if (product == null) return NotFound();

            model.AvailableCategories = await LoadCategoriesAsync(companyId);
            model.Images = product.Images.OrderBy(i => i.SortOrder).ToList();

            if (!ModelState.IsValid) return View(model);

            var slug = string.IsNullOrWhiteSpace(model.Slug)
                ? SlugGenerator.Generate(model.Name)
                : model.Slug.Trim();

            if (_shop.Products.Any(p => p.CompanyId == companyId && p.Slug == slug && p.Id != product.Id))
            {
                ModelState.AddModelError(nameof(model.Slug), "That URL slug is already in use.");
                return View(model);
            }

            product.CategoryId = model.CategoryId;
            product.Name = model.Name.Trim();
            product.Slug = slug;
            product.ShortDescription = model.ShortDescription?.Trim();
            product.Description = model.Description?.Trim();
            product.Sku = model.Sku?.Trim();
            product.Price = model.Price;
            product.CompareAtPrice = model.CompareAtPrice;
            product.TrackStock = model.TrackStock;
            product.StockQuantity = model.StockQuantity;
            product.AllowBackorder = model.AllowBackorder;
            product.IsActive = model.IsActive;
            product.IsFeatured = model.IsFeatured;
            product.WeightKg = model.WeightKg;
            product.UpdatedAtUtc = DateTime.UtcNow;

            await _shop.SaveChangesAsync();

            TempData["StatusMessage"] = $"Updated '{product.Name}'.";
            return RedirectToAction(nameof(EditProduct), new { id = product.Id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteProduct(int id)
        {
            var companyId = await GetShopCompanyIdAsync();

            var product = await _shop.Products
                .Include(p => p.Images)
                .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId);

            if (product == null) return NotFound();

            // Image files are removed alongside the rows, or the shared folder
            // accumulates orphans nobody will ever identify.
            foreach (var image in product.Images)
            {
                _images.Delete(image.Path);
            }

            var name = product.Name;
            _shop.Products.Remove(product);
            await _shop.SaveChangesAsync();

            TempData["StatusMessage"] = $"Deleted '{name}'.";
            return RedirectToAction(nameof(Index));
        }

        // ==================== IMAGES ====================

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(6 * 1024 * 1024)]
        public async Task<IActionResult> UploadImage(int productId, IFormFile? file,
            CancellationToken cancellationToken)
        {
            var companyId = await GetShopCompanyIdAsync();

            var product = await _shop.Products
                .Include(p => p.Images)
                .FirstOrDefaultAsync(p => p.Id == productId && p.CompanyId == companyId);

            if (product == null) return NotFound();

            if (file == null)
            {
                TempData["StatusMessage"] = "Choose an image to upload.";
                return RedirectToAction(nameof(EditProduct), new { id = productId });
            }

            var result = await _images.SaveAsync(file, cancellationToken);

            if (!result.Success)
            {
                TempData["StatusMessage"] = result.Error;
                TempData["UploadFailed"] = true;
                return RedirectToAction(nameof(EditProduct), new { id = productId });
            }

            _shop.ProductImages.Add(new ProductImage
            {
                ProductId = productId,
                Path = result.Path!,
                AltText = product.Name,
                SortOrder = product.Images.Count
            });

            await _shop.SaveChangesAsync();

            TempData["StatusMessage"] = "Image uploaded.";
            return RedirectToAction(nameof(EditProduct), new { id = productId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteImage(int id)
        {
            var companyId = await GetShopCompanyIdAsync();

            var image = await _shop.ProductImages
                .Include(i => i.Product)
                .FirstOrDefaultAsync(i => i.Id == id && i.Product.CompanyId == companyId);

            if (image == null) return NotFound();

            var productId = image.ProductId;

            _images.Delete(image.Path);
            _shop.ProductImages.Remove(image);
            await _shop.SaveChangesAsync();

            TempData["StatusMessage"] = "Image removed.";
            return RedirectToAction(nameof(EditProduct), new { id = productId });
        }

        // ==================== CATEGORIES ====================

        public async Task<IActionResult> Categories()
        {
            var companyId = await GetShopCompanyIdAsync();

            var categories = await _shop.Categories
                .Where(c => c.CompanyId == companyId)
                .Select(c => new CategoryViewModel
                {
                    Id = c.Id,
                    Name = c.Name,
                    Slug = c.Slug,
                    Description = c.Description,
                    SortOrder = c.SortOrder,
                    IsActive = c.IsActive,
                    ProductCount = c.Products.Count
                })
                .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
                .ToListAsync();

            return View(categories);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateCategory(CategoryViewModel model)
        {
            var companyId = await GetShopCompanyIdAsync();

            if (string.IsNullOrWhiteSpace(model.Name))
            {
                TempData["StatusMessage"] = "A category name is required.";
                return RedirectToAction(nameof(Categories));
            }

            var name = model.Name.Trim();

            var slug = SlugGenerator.GenerateUnique(name,
                s => _shop.Categories.Any(c => c.CompanyId == companyId && c.Slug == s));

            _shop.Categories.Add(new Category
            {
                CompanyId = companyId,
                Name = name,
                Slug = slug,
                Description = model.Description?.Trim(),
                SortOrder = model.SortOrder,
                IsActive = true
            });

            await _shop.SaveChangesAsync();

            TempData["StatusMessage"] = $"Created category '{name}'.";
            return RedirectToAction(nameof(Categories));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteCategory(int id)
        {
            var companyId = await GetShopCompanyIdAsync();

            var category = await _shop.Categories
                .FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == companyId);

            if (category == null) return NotFound();

            // Products survive, becoming uncategorised - the foreign key is
            // configured SetNull precisely so that tidying the category list
            // cannot silently delete stock records.
            var name = category.Name;
            _shop.Categories.Remove(category);
            await _shop.SaveChangesAsync();

            TempData["StatusMessage"] = $"Deleted '{name}'. Its products are now uncategorised.";
            return RedirectToAction(nameof(Categories));
        }

        private async Task<List<Category>> LoadCategoriesAsync(int companyId) =>
            await _shop.Categories
                .Where(c => c.CompanyId == companyId)
                .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
                .ToListAsync();

        /// <summary>
        /// Movement history for one product - the reasoning behind whatever
        /// its current count says.
        /// </summary>
        public async Task<IActionResult> StockHistory(int id)
        {
            var companyId = await GetShopCompanyIdAsync();

            var product = await _shop.Products
                .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId);

            if (product == null) return NotFound();

            var movements = await _shop.StockMovements
                .Where(m => m.ProductId == id)
                .OrderByDescending(m => m.CreatedAtUtc)
                .Take(200)
                .ToListAsync();

            ViewBag.Product = product;
            return View(movements);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AdjustStock(
            int productId, int change, string? notes, CancellationToken cancellationToken)
        {
            var companyId = await GetShopCompanyIdAsync();

            var product = await _shop.Products
                .FirstOrDefaultAsync(p => p.Id == productId && p.CompanyId == companyId, cancellationToken);

            if (product == null) return NotFound();

            var reason = change > 0
                ? Trustline.Shop.Models.StockMovementReason.Purchase
                : Trustline.Shop.Models.StockMovementReason.Adjustment;

            var result = await _stock.AdjustAsync(
                productId, change, reason, notes, null, cancellationToken);

            TempData["StatusMessage"] = result.Success
                ? $"Stock updated. {product.Name} now shows {product.StockQuantity}."
                : result.Error;

            return RedirectToAction(nameof(EditProduct), new { id = productId });
        }

        /// <summary>
        /// Promotes an image to first, making it the listing thumbnail.
        ///
        /// The operation people actually reach for. Moving an image from
        /// fourth to first with the arrows takes three clicks; this takes one.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MakePrimaryImage(int id)
        {
            var companyId = await GetShopCompanyIdAsync();

            var image = await _shop.ProductImages
                .Include(i => i.Product)
                .FirstOrDefaultAsync(i => i.Id == id && i.Product.CompanyId == companyId);

            if (image == null) return NotFound();

            var siblings = await _shop.ProductImages
                .Where(i => i.ProductId == image.ProductId)
                .OrderBy(i => i.SortOrder)
                .ToListAsync();

            siblings.Remove(siblings.First(i => i.Id == id));
            siblings.Insert(0, image);

            for (var i = 0; i < siblings.Count; i++)
            {
                siblings[i].SortOrder = i;
            }

            await _shop.SaveChangesAsync();

            TempData["StatusMessage"] = "That image is now the listing thumbnail.";
            return RedirectToAction(nameof(EditProduct), new { id = image.ProductId });
        }
        /// <summary>
        /// Moves an image one position earlier or later.
        ///
        /// Buttons rather than drag-and-drop: a product carries three or four
        /// images, and drag ordering is machinery worth its complexity when
        /// you are arranging twenty things, not four. Buttons also work
        /// identically on a phone, where dragging inside a page that scrolls
        /// is genuinely awkward.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MoveImage(int id, int direction)
        {
            var companyId = await GetShopCompanyIdAsync();

            var image = await _shop.ProductImages
                .Include(i => i.Product)
                .FirstOrDefaultAsync(i => i.Id == id && i.Product.CompanyId == companyId);

            if (image == null) return NotFound();

            var siblings = await _shop.ProductImages
                .Where(i => i.ProductId == image.ProductId)
                .OrderBy(i => i.SortOrder)
                .ToListAsync();

            var index = siblings.FindIndex(i => i.Id == id);
            var target = index + (direction < 0 ? -1 : 1);

            if (target < 0 || target >= siblings.Count)
            {
                // Already at an end. Silently ignored rather than erroring -
                // the button should not have been available, and telling
                // someone off for a no-op is worse than doing nothing.
                return RedirectToAction(nameof(EditProduct), new { id = image.ProductId });
            }

            (siblings[index], siblings[target]) = (siblings[target], siblings[index]);

            // Renumbered from zero rather than swapping two values. Uploads
            // and deletions leave gaps in SortOrder over time, and a swap
            // between non-adjacent numbers would not reorder anything.
            for (var i = 0; i < siblings.Count; i++)
            {
                siblings[i].SortOrder = i;
            }

            await _shop.SaveChangesAsync();

            return RedirectToAction(nameof(EditProduct), new { id = image.ProductId });
        }
    }

}