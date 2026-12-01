using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TechZone.Data;
using TechZone.Models;

namespace TechZone.Services;

public sealed class PcBuilderCatalog
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public bool Demo { get; }
    public IReadOnlyDictionary<string, PcPart> Parts { get; private set; }
    public PcPreset[] Presets { get; }
    public bool Enabled => Parts.Count > 0;

    public PcBuilderCatalog(IConfiguration config, IWebHostEnvironment environment)
    {
        Demo = environment.IsDevelopment() && config.GetValue<bool>("PcBuilder:DemoCatalog");
        var path = Demo ? "Data/PcBuilder/catalog.demo.json" : config["PcBuilder:Manifest"];
        var manifest = string.IsNullOrWhiteSpace(path) ? new PcManifest([], []) :
            JsonSerializer.Deserialize<PcManifest>(File.ReadAllText(Path.GetFullPath(path, environment.ContentRootPath)), Json)
            ?? throw new InvalidOperationException("Hồ sơ Ráp PC 3D đang trống.");
        if (manifest.Parts is null || manifest.Presets is null || manifest.Parts.Any(part => part is null) ||
            manifest.Presets.Any(preset => preset is null))
            throw new InvalidOperationException("Hồ sơ Ráp PC 3D thiếu danh sách linh kiện hoặc cấu hình hợp lệ.");
        foreach (var part in manifest.Parts)
        {
            if (!ValidCode(part.Code) || !ValidCode(part.Asset) ||
                !File.Exists(Path.Combine(environment.WebRootPath, "models", "pc", part.Asset + ".glb")) ||
                string.IsNullOrWhiteSpace(part.Name) || string.IsNullOrWhiteSpace(part.Sku) || part.Sku.Length > 80 || part.Specs is null ||
                !Uri.TryCreate(part.Source, UriKind.Absolute, out var source) || source.Scheme != Uri.UriSchemeHttps ||
                (Demo ? part.DemoPrice <= 0 : part.ProductId is null or <= 0))
                throw new InvalidOperationException($"Hồ sơ linh kiện không hợp lệ ({part.Code}).");
        }
        Parts = manifest.Parts.ToDictionary(part => part.Code, StringComparer.Ordinal);
        if (!Demo && Parts.Values.Select(part => (part.ProductId, part.VariantId)).Distinct().Count() != Parts.Count)
            throw new InvalidOperationException("Mỗi sản phẩm hoặc phiên bản bán chỉ được gắn với một hồ sơ linh kiện.");
        if (!Demo && Parts.Values.GroupBy(part => part.ProductId).Any(group => group.Select(part => part.Slot).Distinct().Count() > 1))
            throw new InvalidOperationException("Một sản phẩm Ráp PC 3D chỉ có thể thuộc một nhóm linh kiện.");
        Presets = manifest.Presets;
        if (Presets.Select(p => p.Code).Distinct(StringComparer.Ordinal).Count() != Presets.Length)
            throw new InvalidOperationException("Trùng mã cấu hình Ráp PC 3D.");
        foreach (var preset in Presets)
        {
            if (!ValidCode(preset.Code) || preset.Parts is null || preset.Parts.Length != PcCompatibility.Slots.Length ||
                !preset.Parts.Select((code, index) => Parts.TryGetValue(code, out var part) && (int)part.Slot == index).All(valid => valid) ||
                (!Demo && string.IsNullOrWhiteSpace(preset.AssemblyRecord)))
                throw new InvalidOperationException($"Cấu hình không hợp lệ hoặc thiếu hồ sơ lắp thử ({preset.Code}).");
            if (Demo) continue;
            var fit = PcCompatibility.Evaluate(preset.Parts.Select(code => Parts[code]).ToDictionary(part => part.Slot),
                preset.GpuPowerCableFits);
            if (fit.Status != "compatible")
            {
                var issues = string.Join(" ", fit.Checks.Select(check => check.Message));
                throw new InvalidOperationException($"Cấu hình mở bán chưa đạt kiểm tra tương thích ({preset.Code}). {issues}");
            }
        }
    }

    public async Task PrepareAsync(AppDbContext db)
    {
        if (!Enabled) return;
        if (!Demo)
        {
            var ids = Parts.Values.Select(p => p.ProductId!.Value).Distinct().ToArray();
            var products = await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id))
                .Include(p => p.Category).Include(p => p.Variants).ToDictionaryAsync(p => p.Id);
            foreach (var part in Parts.Values)
            {
                if (!products.TryGetValue(part.ProductId!.Value, out var product) || product.Category.Slug != "linh-kien-pc" ||
                    (part.VariantId is { } variant ? !product.Variants.Any(v => v.Id == variant) : product.Variants.Count > 0))
                    throw new InvalidOperationException($"Mã sản phẩm hoặc phiên bản trong hồ sơ không hợp lệ ({part.Code}).");
            }
            return;
        }

        const string prefix = "Ráp PC 3D · Mã demo ";
        var category = await db.Categories.SingleAsync(c => c.Slug == "linh-kien-pc");
        var brands = await db.Brands.ToDictionaryAsync(b => b.Ten, StringComparer.OrdinalIgnoreCase);
        var catalogNames = Parts.Values.Select(part => part.DemoCatalogProductName).OfType<string>().ToArray();
        var existing = await db.Products.AsNoTracking().Where(p => p.CategoryId == category.Id &&
                (catalogNames.Contains(p.Ten) || (p.MoTa != null && p.MoTa.StartsWith(prefix))))
            .Include(p => p.Variants).ToListAsync();
        var generated = existing.Where(p => p.MoTa?.StartsWith(prefix, StringComparison.Ordinal) == true)
            .ToDictionary(p => p.MoTa!, StringComparer.Ordinal);
        // shortcut: dùng tên và hãng cho hai SKU demo đã đối chiếu, chuyển sang mã SKU khi catalog có trường này.
        var singleSkuProducts = existing.Where(p => p.Variants.Count == 0).ToLookup(p => (p.Ten, p.BrandId));
        var entries = new List<(PcPart Part, Product Product)>();
        foreach (var part in Parts.Values)
        {
            var tag = prefix + part.Code;
            brands.TryGetValue(part.Brand, out var brand);
            var matches = part.DemoCatalogProductName is { } name && brand is not null
                ? singleSkuProducts[(name, brand.Id)].Take(2).ToArray() : [];
            var product = matches.Length == 1 ? matches[0] : generated.GetValueOrDefault(tag);
            if (product is null)
            {
                if (brand is null)
                {
                    brand = new Brand { Ten = part.Brand };
                    db.Brands.Add(brand);
                    brands.Add(part.Brand, brand);
                }
                product = new Product { Ten = part.Name, MoTa = tag, Category = category, Brand = brand, Gia = part.DemoPrice, TonKho = 12 };
                product.Images.Add(new ProductImage { Url = $"/images/pc/{part.Asset}.webp", LaAnhChinh = true });
                if (part.DemoVariant is not null)
                    product.Variants.Add(new ProductVariant { TenBienThe = part.DemoVariant, TonKho = 12 });
                db.Products.Add(product);
            }
            entries.Add((part, product));
        }
        await db.SaveChangesAsync();
        Parts = entries.ToDictionary(entry => entry.Part.Code,
            entry => entry.Part with { ProductId = entry.Product.Id, VariantId = entry.Product.Variants.SingleOrDefault()?.Id },
            StringComparer.Ordinal);
    }

    public PcFit Evaluate(IReadOnlyDictionary<PcSlot, PcPart> parts) => PcCompatibility.Evaluate(parts,
        Demo ? true : FindAssembly(PcCompatibility.Slots.Select(slot => parts.GetValueOrDefault(slot)?.Code ?? ""))?.GpuPowerCableFits);

    public bool IsVerifiedAssembly(string[] codes) => Demo || FindAssembly(codes) is not null;

    private PcPreset? FindAssembly(IEnumerable<string> codes) => Presets.FirstOrDefault(preset =>
        !string.IsNullOrWhiteSpace(preset.AssemblyRecord) && preset.Parts.SequenceEqual(codes, StringComparer.Ordinal));

    private static bool ValidCode(string value) => !string.IsNullOrEmpty(value) && Regex.IsMatch(value, "^[a-z0-9-]{1,40}$");
}
