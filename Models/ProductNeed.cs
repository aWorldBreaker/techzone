namespace TechZone.Models;

public sealed record ProductNeed(string Key, string Title, string Departments, string[] CategorySlugs,
    (string Slug, string Role) Accessory)
{
    public static IReadOnlyList<ProductNeed> All { get; } =
    [
        new("lam-viec", "Làm việc & học tập", "Laptop, tablet", ["laptop", "tablet"], ("tai-nghe", "Tai nghe để họp")),
        new("chup-anh", "Chụp ảnh & quay video", "Điện thoại", ["dien-thoai"], ("tai-nghe", "Tai nghe để nghe lại video")),
        new("nghe-nhac", "Nghe nhạc & di chuyển", "Tai nghe", ["tai-nghe"], ("dien-thoai", "Điện thoại phát nhạc")),
    ];

    public static ProductNeed? Find(string? key) => All.FirstOrDefault(need => need.Key == key);

    public string[] SpecFields => Key switch
    {
        "chup-anh" => ["camera", "screen", "battery"],
        "lam-viec" => ["chip", "memory", "graphics", "screen", "battery"],
        "nghe-nhac" => ["battery", "feature"],
        _ => []
    };

    public string[] SpecsFor(Product product, ProductVariant? variant = null)
    {
        var specs = product.Specs;
        string?[] fields = Key switch
        {
            "lam-viec" when variant is not null => [specs?.Chip],
            "lam-viec" => [specs?.Chip, specs?.Ram, specs?.Rom],
            "chup-anh" => [specs?.Camera, specs?.ManHinh, specs?.Pin],
            "nghe-nhac" => [specs?.ThongSoKhac?.Split(',')[0].Trim(), specs?.Pin],
            _ => [],
        };
        if (variant is not null) fields = [variant.TenBienThe, .. fields];
        return fields.Where(field => !string.IsNullOrWhiteSpace(field)).Select(field => field!).ToArray();
    }
}
