namespace TechZone.Models;

public sealed record CompareColumn(Product Product, ProductVariant? Variant, decimal Price)
{
    public decimal ListPrice => Product.Gia + (Variant?.GiaThem ?? 0);
    public bool NeedsVariant => Variant is null && Product.Variants.Count > 0;
}

public sealed record ComparePage(
    IReadOnlyList<CompareColumn> Columns, Category? Category, IReadOnlyList<Category> Categories,
    ProductNeed? Need, string? CatalogUrl)
{
    public CompareSummary? Summary { get; init; }

    public List<(string Key, string Label, Func<CompareColumn, string?> Value)> SpecificationRows()
    {
        var fields = Need?.SpecFields ?? [];
        var details = Columns.ToDictionary(c => c.Product.Id, c => ProductSpecs.ComparisonDetails(c.Product.Specs?.ThongSoKhac));
        var rows = new List<(string Key, string Label, Func<CompareColumn, string?> Value)>
        {
            ("chip", "Chip", c => c.Product.Specs?.Chip),
            ("memory", "RAM", c => Memory(c, c.Variant?.Ram, c.Product.Specs?.Ram)),
            ("memory", Category?.Slug == "linh-kien-pc" ? "Dung lượng" : "Bộ nhớ", c => Memory(c, c.Variant?.Rom, c.Product.Specs?.Rom)),
            ("battery", Category?.Slug == "tai-nghe" ? "Thời lượng pin" : "Pin", c => c.Product.Specs?.Pin),
            ("screen", "Màn hình", c => c.Product.Specs?.ManHinh),
            ("camera", "Camera", c => c.Product.Specs?.Camera),
            ("graphics", "Card đồ họa", c => c.Product.Specs?.CardDoHoa),
        };
        foreach (var label in details.Values.SelectMany(d => d.Fields.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
            rows.Add(("feature", label, c => details[c.Product.Id].Fields.GetValueOrDefault(label)));
        rows.Add(("feature", "Tính năng", c => details[c.Product.Id].Notes));

        return rows.Where(row => Columns.Any(c => !string.IsNullOrWhiteSpace(row.Value(c))))
            .OrderBy(row => SortOrder(row.Key)).ToList();

        int SortOrder(string key)
        {
            var index = Array.IndexOf(fields, key);
            return index >= 0 ? index : fields.Length;
        }
    }

    private static string? Memory(CompareColumn column, string? variantValue, string? referenceValue) =>
        column.Variant is not null && string.IsNullOrWhiteSpace(variantValue) && !string.IsNullOrWhiteSpace(referenceValue)
            ? $"{referenceValue} (tham chiếu)" : variantValue ?? referenceValue;
}

public sealed record CompareHighlight(string Label, IReadOnlyList<string?> Values, string? Meaning);
public sealed record CompareSummary(IReadOnlyList<CompareHighlight> Highlights, bool UsedAi = false);
