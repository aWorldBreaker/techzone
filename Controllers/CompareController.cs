using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using TechZone.Data;
using TechZone.Models;
using TechZone.Services;

namespace TechZone.Controllers;

public class CompareController : Controller
{
    private readonly AppDbContext _db;
    private readonly PriceCalculationService _gia;

    public CompareController(AppDbContext db, PriceCalculationService gia)
    {
        _db = db;
        _gia = gia;
    }

    public async Task<IActionResult> Index(string? nhuCau = null, string? catalogUrl = null, int? categoryId = null) =>
        View(await LoadPageAsync(nhuCau, catalogUrl, categoryId));

    [HttpPost]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(ProductAdvisor.RateLimitPolicy)]
    public async Task<IActionResult> TomTat([FromServices] ProductAdvisor advisor, string? nhuCau, string? catalogUrl,
        int? categoryId, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var page = await LoadPageAsync(nhuCau, catalogUrl, categoryId, cancellationToken);
        if (page.Columns.Count < 2) return Back(null, nhuCau, catalogUrl, categoryId);
        return View(nameof(Index), page with { Summary = await advisor.SummarizeAsync(page, cancellationToken) });
    }

    private async Task<ComparePage> LoadPageAsync(string? nhuCau, string? catalogUrl, int? categoryId,
        CancellationToken cancellationToken = default)
    {
        var picks = CompareSelection.Read(HttpContext.Session);
        var ids = picks.Select(pick => pick.ProductId).ToArray();
        var pickedCategories = await _db.Products.AsNoTracking().Where(p => ids.Contains(p.Id))
            .Select(p => new { p.Id, p.Category }).ToDictionaryAsync(p => p.Id, p => p.Category, cancellationToken);
        var categories = ids.Reverse().Where(pickedCategories.ContainsKey)
            .Select(id => pickedCategories[id]).DistinctBy(c => c.Id).ToList();
        var need = ProductNeed.Find(nhuCau);
        var category = categoryId.HasValue
            ? categories.FirstOrDefault(c => c.Id == categoryId)
                ?? await _db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == categoryId, cancellationToken)
            : null;
        category ??= categories.FirstOrDefault(c => need is null || need.CategorySlugs.Contains(c.Slug));
        if (category is null && need?.CategorySlugs is [var onlySlug])
            category = await _db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Slug == onlySlug, cancellationToken);
        if (category is not null && need?.CategorySlugs.Contains(category.Slug) != true)
            need = ProductNeed.All.FirstOrDefault(n => n.CategorySlugs.Contains(category.Slug));

        var activeCategoryId = category?.Id;
        var categoryPicks = picks.Where(pick => pickedCategories.TryGetValue(pick.ProductId, out var selectedCategory)
                && selectedCategory.Id == activeCategoryId).Take(CompareSelection.Limit).ToArray();
        var selectedIds = categoryPicks.Select(pick => pick.ProductId).ToArray();
        var products = await _db.Products.AsNoTracking().AsSplitQuery()
            .Include(p => p.Images)
            .Include(p => p.Specs)
            .Include(p => p.Category)
            .Include(p => p.Brand)
            .Include(p => p.Variants)
            .Include(p => p.Reviews.Where(r => r.IsApproved))
            .Where(p => selectedIds.Contains(p.Id) && p.CategoryId == activeCategoryId).ToListAsync(cancellationToken);
        var byId = products.ToDictionary(p => p.Id);
        var prices = await _gia.TinhGiaDanhMucAsync(products, DateTime.Now);
        var columns = new List<CompareColumn>();
        foreach (var pick in categoryPicks)
        {
            if (!byId.TryGetValue(pick.ProductId, out var product)) continue;
            var variant = product.Variants.FirstOrDefault(v => v.Id == pick.VariantId);
            columns.Add(new CompareColumn(product, variant, prices[product.Id] + (variant?.GiaThem ?? 0)));
        }

        return new ComparePage(columns, category, categories, need, CatalogUrl(catalogUrl));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Add(int productId, string? returnUrl = null, string? nhuCau = null, int? variantId = null)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var product = await _db.Products.AsNoTracking().Include(p => p.Category)
            .FirstOrDefaultAsync(p => p.Id == productId);
        if (product is null) return NotFound();
        var catalog = CatalogUrl(returnUrl);
        var statusKey = catalog is null ? "Error" : "CatalogCompareError";
        if (variantId.HasValue && !await _db.ProductVariants.AnyAsync(v => v.Id == variantId && v.ProductId == productId))
        {
            TempData[statusKey] = "Phiên bản này không còn khả dụng. Hãy chọn lại phiên bản sản phẩm.";
            return Back(catalog, nhuCau, categoryId: product.CategoryId);
        }

        await CompareSelection.UpdateAsync(HttpContext, async picks =>
        {
            var ids = picks.Select(p => p.ProductId).ToArray();
            var existing = await _db.Products.AsNoTracking().Where(p => ids.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.CategoryId);
            picks.RemoveAll(p => !existing.ContainsKey(p.ProductId));
            var current = picks.FindIndex(p => p.ProductId == productId);
            if (current < 0 && existing.Values.Count(categoryId => categoryId == product.CategoryId) >= CompareSelection.Limit)
            {
                TempData[statusKey] = $"Danh mục {product.Category.Ten} đã đủ {CompareSelection.Limit} sản phẩm. Bỏ một sản phẩm để chọn tiếp.";
                return;
            }

            var successKey = catalog is null ? "Success" : "CatalogCompareStatus";
            if (current < 0)
            {
                picks.Add(new ComparePick(productId, variantId));
                TempData[successKey] = $"Đã thêm {product.Ten} vào so sánh.";
            }
            else if (variantId.HasValue && picks[current].VariantId != variantId)
            {
                picks[current] = new ComparePick(productId, variantId);
                TempData[successKey] = $"Đã cập nhật phiên bản của {product.Ten} trong bảng so sánh.";
            }
            else
            {
                TempData[successKey] = $"{product.Ten} đã có trong bảng so sánh.";
            }
        });
        return Back(catalog, nhuCau, categoryId: product.CategoryId);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Remove(int productId, string? nhuCau = null, string? returnUrl = null, string? catalogUrl = null, int? categoryId = null)
    {
        var catalog = CatalogUrl(returnUrl);
        await CompareSelection.UpdateAsync(HttpContext, picks =>
        {
            if (picks.RemoveAll(p => p.ProductId == productId) > 0 && catalog is not null)
                TempData["CatalogCompareStatus"] = "Đã bỏ sản phẩm khỏi bảng so sánh.";
            return Task.CompletedTask;
        });
        return Back(catalog, nhuCau, catalogUrl, categoryId);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> XoaHet(string? nhuCau = null, string? catalogUrl = null, int? categoryId = null)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        await CompareSelection.UpdateAsync(HttpContext, async picks =>
        {
            if (categoryId is null)
            {
                picks.Clear();
                return;
            }
            var ids = picks.Select(pick => pick.ProductId).ToArray();
            var keep = await _db.Products.AsNoTracking()
                .Where(p => ids.Contains(p.Id) && p.CategoryId != categoryId)
                .Select(p => p.Id).ToListAsync();
            picks.RemoveAll(p => !keep.Contains(p.ProductId));
        });
        return Back(null, nhuCau, catalogUrl, categoryId);
    }

    private string? CatalogUrl(string? url) => !string.IsNullOrEmpty(url) && Url.IsLocalUrl(url)
        && url.EndsWith("#catalog-results", StringComparison.Ordinal) ? url : null;

    private IActionResult Back(string? catalog, string? nhuCau, string? catalogUrl = null, int? categoryId = null) => catalog is not null
        ? LocalRedirect(catalog)
        : RedirectToAction(nameof(Index), new { NhuCau = ProductNeed.Find(nhuCau)?.Key, catalogUrl = CatalogUrl(catalogUrl), categoryId });
}
