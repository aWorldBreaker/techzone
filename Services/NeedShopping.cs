using TechZone.Models;

namespace TechZone.Services;

internal static class NeedShopping
{
    internal static List<CompareColumn> Offers(IEnumerable<Product> products,
        IReadOnlyDictionary<int, decimal> prices, decimal? minimum = null, string? ram = null, string? storage = null)
    {
        var offers = new List<CompareColumn>();
        foreach (var product in products)
        {
            var price = prices[product.Id];
            var variant = product.Variants.Where(v =>
                    (minimum is null || price + v.GiaThem >= minimum) &&
                    MatchesMemory(ram, v.Ram, product.Specs?.Ram) && MatchesMemory(storage, v.Rom, product.Specs?.Rom))
                .MinBy(v => (v.GiaThem, v.Id));
            if (variant is null && (product.Variants.Count > 0 || price < minimum ||
                !MatchesMemory(ram, null, product.Specs?.Ram) || !MatchesMemory(storage, null, product.Specs?.Rom)))
                continue;

            offers.Add(new CompareColumn(product, variant, price + (variant?.GiaThem ?? 0m)));
        }

        return offers.OrderBy(offer => offer.Price).ThenBy(offer => offer.Product.Id).ToList();
    }

    private static bool MatchesMemory(string? filter, string? variant, string? reference) =>
        string.IsNullOrWhiteSpace(filter) || (string.IsNullOrWhiteSpace(variant) ? reference : variant) == filter;

    internal static NeedPriceStep PriceStep(List<CompareColumn> offers, decimal budget, ProductNeed need)
    {
        var within = offers.Where(offer => offer.Price <= budget).MinBy(offer => (-offer.Price, offer.Product.Id));
        var next = offers.FirstOrDefault(offer => offer.Price > budget &&
            (within is null || offer.Product.CategoryId == within.Product.CategoryId));
        if (within is null || next is null) return new NeedPriceStep(within, next, []);

        var comparison = new ComparePage([within, next], within.Product.Category, [], need, null);
        var differences = comparison.SpecificationRows()
            .Select(row => new CompareHighlight(row.Label, [row.Value(within)?.Trim(), row.Value(next)?.Trim()], null))
            .Where(row => row.Values.All(value => !string.IsNullOrWhiteSpace(value) &&
                    !value.EndsWith(" (tham chiếu)", StringComparison.Ordinal)) &&
                !string.Equals(row.Values[0], row.Values[1], StringComparison.OrdinalIgnoreCase))
            .Take(3).ToArray();
        return new NeedPriceStep(within, next, differences);
    }

    internal static NeedBundle Bundle(List<CompareColumn> mainOffers, List<CompareColumn> accessories,
        decimal budget, int? mainId, int? accessoryId)
    {
        var cheapestMain = mainOffers.FirstOrDefault();
        var cheapestAccessory = accessories.FirstOrDefault();
        if (cheapestMain is null)
            return new NeedBundle(null, null, [], [], Notice: "Chưa có món chính còn hàng phù hợp với bộ lọc.");
        if (cheapestAccessory is null)
            return new NeedBundle(null, null, [], [], Notice: "Chưa có món mua kèm còn hàng cho nhu cầu này.");

        var shortfall = cheapestMain.Price + cheapestAccessory.Price - budget;
        if (shortfall > 0)
            return new NeedBundle(null, null, [], [], Shortfall: shortfall);

        var pickedMain = mainOffers.FirstOrDefault(offer => offer.Product.Id == mainId);
        var pickedAccessory = accessories.FirstOrDefault(offer => offer.Product.Id == accessoryId);
        var main = pickedMain ?? cheapestMain;
        var accessory = pickedAccessory ?? cheapestAccessory;
        string? notice = mainId.HasValue && pickedMain is null || accessoryId.HasValue && pickedAccessory is null
            ? "Một món đã chọn không còn trong danh sách phù hợp. Đã cập nhật bộ."
            : null;
        if (main.Price + accessory.Price > budget)
        {
            main = cheapestMain;
            accessory = cheapestAccessory;
            notice = "Tổng giá bộ đã chọn vượt ngân sách. Đã gợi ý bộ rẻ nhất còn hàng.";
        }

        return new NeedBundle(main, accessory,
            mainOffers.Where(offer => offer.Price <= budget - accessory.Price).ToArray(),
            accessories.Where(offer => offer.Price <= budget - main.Price).ToArray(), Notice: notice);
    }
}
