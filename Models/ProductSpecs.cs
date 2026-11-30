using System.ComponentModel.DataAnnotations;

namespace TechZone.Models;

/// <summary>
/// Thong so ky thuat, quan he 1-1 voi Product. Cac truong de null vi khong
/// phai loai san pham nao cung co du: dong ho khong co chip dien thoai,
/// sac du phong khong co RAM/ROM, chuot khong co pin dien thoai...
/// Chi dien dung truong nao co that, khong bia thong so cho san pham khong co.
/// </summary>
public class ProductSpecs
{
    [Key]
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;

    [MaxLength(100)]
    public string? Chip { get; set; }

    [MaxLength(50)]
    public string? Ram { get; set; }

    [MaxLength(50)]
    public string? Rom { get; set; }

    [MaxLength(50)]
    public string? Pin { get; set; }

    [MaxLength(100)]
    public string? ManHinh { get; set; }

    [MaxLength(100)]
    public string? Camera { get; set; }

    [MaxLength(100)]
    public string? CardDoHoa { get; set; }

    [MaxLength(200)]
    public string? ThongSoKhac { get; set; }

    public static (IReadOnlyDictionary<string, string> Fields, string? Notes) ComparisonDetails(string? description)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var notes = new List<string>();
        foreach (var part in description?.Split(", ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [])
        {
            var split = part.IndexOf(':');
            if (split > 0)
            {
                var label = part[..split].Trim();
                var value = part[(split + 1)..].Trim();
                if (label.Length > 0 && value.Length > 0 && fields.TryAdd(label, value)) continue;
            }
            notes.Add(part);
        }
        return (fields, notes.Count == 0 ? null : string.Join(", ", notes));
    }
}
