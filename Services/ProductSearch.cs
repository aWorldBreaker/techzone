using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using TechZone.Models;

namespace TechZone.Services;

internal static class ProductSearch
{
    private const int TypoMatch = 4;

    internal sealed record Result(int Id, string Ten, string Hang, string DanhMuc, string? MoTa, int LuotBan);

    public static async Task<List<Result>> FindAsync(IQueryable<Product> query, string keyword, CancellationToken cancellationToken)
    {
        var key = Fold(keyword);
        if (key.Length == 0) return [];

        // shortcut: normalize the small catalog in memory, use an indexed search field as the catalog grows.
        var products = await query.Select(p => new Result(p.Id, p.Ten, p.Brand.Ten, p.Category.Ten, p.MoTa, p.LuotBan))
            .ToListAsync(cancellationToken);

        var allowTypo = key.Length >= 4 && key.All(char.IsLetter);
        var matches = products.Select(p => (Product: p, Rank: Rank(p, key, allowTypo)))
            .Where(match => match.Rank >= 0).ToArray();
        var hasExact = matches.Any(match => match.Rank < TypoMatch);
        return matches.Where(match => !hasExact || match.Rank < TypoMatch)
            .OrderBy(match => match.Rank)
            .ThenByDescending(match => match.Product.LuotBan)
            .ThenBy(match => match.Product.Id)
            .Select(match => match.Product).ToList();
    }

    private static int Rank(Result product, string key, bool allowTypo)
    {
        var name = Fold(product.Ten);
        if (name.StartsWith(key, StringComparison.Ordinal)) return 0;
        if (name.Contains(key, StringComparison.Ordinal)) return 1;

        var brand = Fold(product.Hang);
        if (brand.Contains(key, StringComparison.Ordinal) || Fold(product.DanhMuc).Contains(key, StringComparison.Ordinal))
            return 2;
        if (product.MoTa is not null && Fold(product.MoTa).Contains(key, StringComparison.Ordinal)) return 3;

        return allowTypo && (NearAnyWord(name, key) || NearAnyWord(brand, key)) ? TypoMatch : -1;
    }

    internal static string Fold(string text) => string.Concat(text.ToLowerInvariant().Normalize(NormalizationForm.FormD)
        .Where(ch => char.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)).Replace('đ', 'd');

    private static bool NearAnyWord(string text, string key) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(word => NearPrefix(word.AsSpan(), key.AsSpan()));

    private static bool NearPrefix(ReadOnlySpan<char> word, ReadOnlySpan<char> key)
    {
        while (!word.IsEmpty && !key.IsEmpty && word[0] == key[0])
        {
            word = word[1..];
            key = key[1..];
        }

        if (key.IsEmpty || word.StartsWith(key[1..], StringComparison.Ordinal)) return true;
        if (word.IsEmpty) return false;

        return word[1..].StartsWith(key, StringComparison.Ordinal)
            || word[1..].StartsWith(key[1..], StringComparison.Ordinal)
            || (word.Length > 1 && key.Length > 1 && word[0] == key[1] && word[1] == key[0]
                && word[2..].StartsWith(key[2..], StringComparison.Ordinal));
    }
}
