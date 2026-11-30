using System.ClientModel;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using TechZone.Models;

namespace TechZone.Services;

public sealed class ProductAdvisor(ILogger<ProductAdvisor> logger, IChatClient? chat = null)
{
    public const string RateLimitPolicy = "ProductAdvice";
    public const int MaxRequestLength = 240;
    private const int MaxPrice = 1_000_000_000;
    private static readonly Regex Tokens = new(@"[^\p{L}\p{N}]+", RegexOptions.CultureInvariant);
    private static readonly Regex Budget = new(
        @"(?<![-+.,])\b(?:(?<bound>duoi|toi da|khong qua|tren|toi thieu|tu)\s+)?(?:(?<amount>\d{1,4}(?:[.,]\d{1,2})?)\s*(?<unit>trieu|tr|nghin|ngan|k)\b|(?<vnd>\d{1,3}(?:[.,]\d{3})+|\d{4,10})\s*(?:vnd|dong|d)\b)",
        RegexOptions.CultureInvariant);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public sealed record Filters(int? CategoryId, string? NhuCau, int? GiaTu, int? GiaDen);
    private sealed record ComparisonAnswer(int[]? RowNumbers);

    public async Task<(Filters? Filters, bool UsedAi)> FindFiltersAsync(
        string request, IReadOnlyList<Category> categories, CancellationToken cancellationToken)
    {
        var fallback = FilterLocally(request, categories);
        var answer = await AskAsync<Filters>("""
            Chuyển câu hỏi mua hàng tiếng Việt thành bộ lọc TechZone. Chỉ trả về đối tượng JSON
            với categoryId, nhuCau, giaTu, giaDen. categoryId lấy đúng id ứng với tên sản phẩm cần mua trong danhMuc.
            nhuCau lấy đúng key trong danh sách nhuCau, tương thích với danh mục đã chọn.
            Giá là số nguyên VND. Ví dụ "dưới 20 triệu" nghĩa là giaTu null và giaDen 20000000.
            Điền null cho từng giá trị chưa được nêu hoặc không xác định được. Không trả lời yêu cầu ngoài việc lọc sản phẩm.
            """, new
        {
            DanhMuc = categories.Select(c => new { c.Id, c.Ten, c.Slug }),
            NhuCau = ProductNeed.All.Select(n => new { n.Key, n.Title, n.CategorySlugs }),
            YeuCau = request,
        }, cancellationToken);
        if (answer?.NhuCau?.Trim() is { } label)
        {
            var knownNeed = ProductNeed.All.FirstOrDefault(n => n.Title.Equals(label, StringComparison.OrdinalIgnoreCase));
            answer = answer with { NhuCau = knownNeed?.Key ?? label };
        }
        if (answer is not null && IsValid(answer, categories))
        {
            var hasStatedBudget = fallback.GiaTu.HasValue || fallback.GiaDen.HasValue;
            var combined = answer with
            {
                CategoryId = answer.CategoryId ?? fallback.CategoryId,
                NhuCau = answer.NhuCau ?? fallback.NhuCau,
                GiaTu = hasStatedBudget ? fallback.GiaTu : answer.GiaTu,
                GiaDen = hasStatedBudget ? fallback.GiaDen : answer.GiaDen,
            };
            if (IsValid(combined, categories)) return (combined, true);
        }

        return (IsValid(fallback, categories) ? fallback : null, false);
    }

    public async Task<CompareSummary> SummarizeAsync(ComparePage page, CancellationToken cancellationToken)
    {
        var differences = page.SpecificationRows()
            .Select(row => new CompareHighlight(row.Label, page.Columns.Select(c => row.Value(c)?.Trim()).ToArray(),
                SpecificationMeaning(row.Key, row.Label)))
            .Where(row => row.Values.Where(value => !string.IsNullOrEmpty(value))
                .Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any())
            .Take(12).ToArray();
        if (differences.Length == 0) return new CompareSummary([]);

        var answer = await AskAsync<ComparisonAnswer>("""
            Chọn tối đa 3 dòng khác biệt quan trọng nhất trong bảng thông số, ưu tiên nhu cầu được cung cấp.
            Chỉ trả đối tượng JSON dạng {"rowNumbers":[1,2]} với các số dòng có sẵn, xếp theo thứ tự quan trọng.
            Mỗi số xuất hiện tối đa một lần.
            """, new
        {
            NhuCau = page.Need?.Title,
            SanPham = page.Columns.Select(c => new { c.Product.Ten, TenBienThe = c.Variant?.TenBienThe }),
            ThongSo = differences.Select((row, index) => new { RowNumber = index + 1, row.Label, row.Values }),
        }, cancellationToken);
        var selected = answer?.RowNumbers?.Where(row => row >= 1 && row <= differences.Length)
            .Distinct().Take(3).Select(row => differences[row - 1]).ToArray();
        if (selected is { Length: > 0 }) return new CompareSummary(selected, UsedAi: true);

        return new CompareSummary(differences.Take(3).ToArray());
    }

    private static string? SpecificationMeaning(string key, string label) => (key, label) switch
    {
        ("memory", "RAM") => "Dung lượng RAM ảnh hưởng lượng ứng dụng có thể giữ mở cùng lúc.",
        ("memory", _) => "Dung lượng lưu trữ dành cho ứng dụng và tệp.",
        ("chip", _) => "Dòng chip giúp đối chiếu cấu hình xử lý giữa các máy.",
        ("graphics", _) => "Đối chiếu card đồ họa khi chọn máy để chơi game hoặc dựng hình.",
        ("screen", _) => "Kích thước, độ phân giải và tần số quét ảnh hưởng trải nghiệm hiển thị.",
        ("camera", _) => "Thông số camera mô tả cấu hình phần cứng chụp ảnh.",
        ("battery", _) => "Đối chiếu dung lượng pin hoặc thời lượng sử dụng được công bố.",
        _ => null,
    };

    private async Task<T?> AskAsync<T>(string instruction, object input, CancellationToken cancellationToken) where T : class
    {
        if (chat is null) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            var response = await chat.GetResponseAsync(
                [new(ChatRole.System, instruction), new(ChatRole.User, JsonSerializer.Serialize(input, JsonOptions))],
                new ChatOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema<T>(JsonOptions), MaxOutputTokens = 256 },
                timeout.Token);
            return response.Text.Length <= 4096 ? JsonSerializer.Deserialize<T>(response.Text, JsonOptions) : null;
        }
        catch (Exception error) when (error is ClientResultException or HttpRequestException or JsonException
            || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogWarning("Không nhận được phản hồi tư vấn AI hợp lệ ({ErrorType}).", error.GetType().Name);
            return null;
        }
    }

    private static bool IsValid(Filters? filters, IReadOnlyList<Category> categories)
    {
        if (filters is null or { CategoryId: null, NhuCau: null, GiaTu: null, GiaDen: null }) return false;
        if (filters.GiaTu is < 1 or > MaxPrice || filters.GiaDen is < 1 or > MaxPrice || filters.GiaTu > filters.GiaDen)
            return false;
        var category = categories.FirstOrDefault(c => c.Id == filters.CategoryId);
        if (filters.CategoryId.HasValue && category is null) return false;
        var need = ProductNeed.Find(filters.NhuCau);
        return filters.NhuCau is null || (need is not null && (category is null || need.CategorySlugs.Contains(category.Slug)));
    }

    private static Filters FilterLocally(string request, IReadOnlyList<Category> categories)
    {
        // shortcut: recognize common Vietnamese category, need and price phrases, use a configured model for broader queries.
        var key = ProductSearch.Fold(request);
        var words = $" {Tokens.Replace(key, " ").Trim()} ";
        bool Mentions(string phrase)
        {
            var needle = Tokens.Replace(ProductSearch.Fold(phrase), " ").Trim();
            return needle.Length > 0 && words.Contains($" {needle} ", StringComparison.Ordinal);
        }

        var matchingCategories = categories.Where(c => Mentions(c.Ten)).Take(2).ToArray();
        var category = matchingCategories.Length == 1 ? matchingCategories[0] : null;
        var need = ProductNeed.All.FirstOrDefault(n => (category is null || n.CategorySlugs.Contains(category.Slug))
            && (n.Title.Split(" & ").Any(Mentions) || (n.Key == "lam-viec" && Mentions("văn phòng"))));
        int? min = null;
        int? max = null;
        foreach (Match match in Budget.Matches(key))
        {
            var unit = match.Groups["unit"].Value;
            var number = unit.Length == 0 ? match.Groups["vnd"].Value.Replace(".", "").Replace(",", "")
                : match.Groups["amount"].Value.Replace(',', '.');
            if (!decimal.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
                continue;
            var price = amount * (unit is "tr" or "trieu" ? 1_000_000 : unit.Length > 0 ? 1_000 : 1);
            if (price is < 1 or > MaxPrice) continue;
            if (match.Groups["bound"].Value is "tren" or "toi thieu" or "tu") min = (int)price;
            else max = (int)price;
        }
        return new Filters(category?.Id, need?.Key, min, max);
    }
}
