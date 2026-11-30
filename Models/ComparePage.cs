namespace TechZone.Models;

public sealed record CompareColumn(Product Product, ProductVariant? Variant, decimal Price)
{
    public decimal ListPrice => Product.Gia + (Variant?.GiaThem ?? 0);
    public bool NeedsVariant => Variant is null && Product.Variants.Count > 0;
}

public sealed record ComparePage(
    IReadOnlyList<CompareColumn> Columns, Category? Category, IReadOnlyList<Category> Categories,
    ProductNeed? Need, string? CatalogUrl);
