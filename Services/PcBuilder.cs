using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using TechZone.Data;
using TechZone.Models;

namespace TechZone.Services;

public sealed class PcBuilder(AppDbContext db, PcBuilderCatalog catalog, PriceCalculationService prices,
    CartService cart, IDataProtectionProvider protection)
{
    private readonly ITimeLimitedDataProtector _quotes = protection.CreateProtector("TechZone.PcBuildQuote.v1")
        .ToTimeLimitedDataProtector();

    private sealed record QuotedLine(string Code, int ProductId, int? VariantId, int QuantityInCart, decimal Price);
    private sealed record QuoteData(string Session, Guid Operation, QuotedLine[] Lines);
    private sealed record Build(PcBuildView View, List<CartLine>? Merged, QuotedLine[] QuoteLines);

    public async Task<PcBuildView> PreviewAsync(string?[] requested, string? activeSlot, string session,
        string? notice, CancellationToken cancellationToken) =>
        (await EvaluateAsync(requested, activeSlot, session, notice, cancellationToken)).View;

    public async Task<(bool Added, PcBuildView? View)> AddAsync(PcBuildInput input, ISession session, CancellationToken cancellationToken)
    {
        var (quote, expires) = ReadQuote(input.Quote, session.Id);
        var requested = input.Codes();
        if (quote is not null && quote.Lines.Select(line => line.Code).SequenceEqual(requested, StringComparer.Ordinal)
            && cart.HasPcBuildOperation(quote.Operation)) return (true, null);

        var build = await EvaluateAsync(requested, input.ActiveSlot, session.Id, null, cancellationToken);
        if (build.Merged is null || build.View.Quote is null)
            return (false, build.View);
        if (quote is null)
            return (false, build.View with { Notice = "Vui lòng kiểm tra lại giá và số lượng trước khi thêm cả bộ." });
        if (!quote.Lines.SequenceEqual(build.QuoteLines))
        {
            var changedPrices = build.QuoteLines.Where(current => quote.Lines.Any(previous =>
                previous.Code == current.Code && previous.Price != current.Price)).Select(line => catalog.Parts[line.Code].Name).ToArray();
            var notice = changedPrices.Length == 0 ? "Số lượng trong giỏ hoặc cấu hình đã thay đổi." :
                $"Giá đã đổi cho {string.Join(", ", changedPrices)}.";
            return (false, build.View with { Notice = $"{notice} Vui lòng xem lại tạm tính trước khi thêm cả bộ." });
        }

        cart.SavePcBuild(build.Merged, quote.Operation, expires);
        await session.CommitAsync(cancellationToken);
        return (true, null);
    }

    private (QuoteData? Data, DateTimeOffset Expires) ReadQuote(string? quote, string session)
    {
        if (string.IsNullOrWhiteSpace(quote) || quote.Length > 5_000) return default;
        try
        {
            var decoded = JsonSerializer.Deserialize<QuoteData>(_quotes.Unprotect(quote, out var expires));
            return decoded?.Session == session ? (decoded, expires) : default;
        }
        catch (CryptographicException)
        {
            return default;
        }
    }

    private async Task<Build> EvaluateAsync(string?[] requested, string? activeSlot, string session,
        string? notice, CancellationToken cancellationToken)
    {
        var ids = catalog.Parts.Values.Select(part => part.ProductId!.Value).Distinct().ToArray();
        var products = await db.Products.AsNoTracking().Where(product => ids.Contains(product.Id) && product.Category.Slug == "linh-kien-pc")
            .Include(product => product.Images).Include(product => product.Variants).AsSplitQuery().ToListAsync(cancellationToken);
        var now = DateTime.Now;
        var basePrices = await prices.TinhGiaDanhMucAsync(products, now);
        var productById = products.ToDictionary(product => product.Id);
        var offers = new Dictionary<string, PcOffer>(StringComparer.Ordinal);
        foreach (var part in catalog.Parts.Values)
        {
            if (!productById.TryGetValue(part.ProductId!.Value, out var product)) continue;
            var variant = product.Variants.FirstOrDefault(v => v.Id == part.VariantId);
            if (variant is null && (part.VariantId.HasValue || product.Variants.Count > 0)) continue;
            offers.Add(part.Code, new PcOffer(part, product.Id, variant?.Id, variant?.TenBienThe,
                basePrices[product.Id] + (variant?.GiaThem ?? 0), product.TonKho, product.AnhDaiDien));
        }

        var picked = new Dictionary<PcSlot, PcOffer>();
        foreach (var slot in PcCompatibility.Slots)
        {
            var code = requested[(int)slot];
            if (string.IsNullOrWhiteSpace(code)) continue;
            if (code.Length <= 40 && offers.TryGetValue(code, out var offer) && offer.Part.Slot == slot)
                picked.Add(slot, offer);
            else
                notice ??= catalog.Parts.TryGetValue(code, out var part) && part.Slot == slot
                    ? $"{part.Name} không còn khả dụng. Hãy chọn lại linh kiện này."
                    : $"{PcCompatibility.Label(slot)} không còn khả dụng với mã đã chọn. Hãy chọn lại linh kiện này.";
        }

        var pickedParts = picked.ToDictionary(item => item.Key, item => item.Value.Part);
        var fit = catalog.Evaluate(pickedParts);
        var codes = PcCompatibility.Slots.Select(slot => picked.GetValueOrDefault(slot)?.Part.Code ?? "").ToArray();
        var proposed = cart.GetLines();
        var quoteLines = new List<QuotedLine>();
        string? quote = null;
        string? purchaseMessage = picked.Count == PcCompatibility.Slots.Length && fit.Status != "conflict" && !catalog.IsVerifiedAssembly(codes)
            ? "Cấu hình này cần hồ sơ lắp thử trước khi mở bán."
            : null;
        if (fit.Status == "compatible" && purchaseMessage is null)
        {
            foreach (var offer in picked.Values)
            {
                var line = proposed.FirstOrDefault(item => item.ProductId == offer.ProductId && item.VariantId == offer.VariantId);
                if (line is null)
                    proposed.Add(new CartLine { ProductId = offer.ProductId, VariantId = offer.VariantId, SoLuong = 1 });
                else
                    line.SoLuong++;
            }
            foreach (var slot in PcCompatibility.Slots)
            {
                var offer = picked[slot];
                var product = productById[offer.ProductId];
                var productLines = proposed.Where(line => line.ProductId == product.Id).ToArray();
                var quantity = productLines.Sum(line => (long)line.SoLuong);
                if (quantity > offer.Stock)
                {
                    purchaseMessage = $"{offer.Part.Name} chỉ còn {offer.Stock} sản phẩm, tính cả số lượng đã có trong giỏ.";
                    break;
                }
                var linePrices = new List<(CartLine Line, GiaApDungResult Price)>();
                foreach (var line in productLines)
                {
                    var variant = product.Variants.FirstOrDefault(v => v.Id == line.VariantId);
                    linePrices.Add((line, await prices.TinhGiaAsync(product, variant?.GiaThem ?? 0, line.SoLuong, now)));
                }
                if (linePrices.Any(line => line.Price.HetQuota) || linePrices.Where(line => line.Price.FlashSaleId.HasValue)
                    .GroupBy(line => line.Price.FlashSaleId).Any(sale => sale.Sum(line => (long)line.Line.SoLuong) >
                        sale.Min(line => line.Price.FlashSaleRemaining)))
                {
                    purchaseMessage = $"{offer.Part.Name} không còn đủ suất Flash Sale cho số lượng trong giỏ.";
                    break;
                }
                var unitPrice = linePrices.Single(line => line.Line.VariantId == offer.VariantId).Price.DonGia;
                picked[slot] = offer with { Price = unitPrice };
                quoteLines.Add(new QuotedLine(offer.Part.Code, product.Id, offer.VariantId, (int)quantity, unitPrice));
            }
            if (purchaseMessage is null)
                quote = _quotes.Protect(JsonSerializer.Serialize(new QuoteData(session, Guid.NewGuid(), quoteLines.ToArray())),
                    TimeSpan.FromMinutes(10));
        }

        var slots = PcCompatibility.Slots.Select(slot =>
        {
            var choices = offers.Values.Where(offer => offer.Part.Slot == slot).Select(offer =>
            {
                var candidate = new Dictionary<PcSlot, PcPart>(pickedParts) { [slot] = offer.Part };
                var issue = catalog.Evaluate(candidate).Checks.Where(check => check.Slots.Contains(PcCompatibility.Key(slot))).ToArray();
                var choiceFit = issue.Any(check => check.Status == "conflict") ? "conflict" : issue.Length == 0 ? "compatible" : "verify";
                return new PcChoice(offer.Part.Code, offer.Part.Name, offer.Price, offer.Stock, choiceFit);
            }).OrderBy(choice => choice.Price).ThenBy(choice => choice.Code).ToArray();
            return new PcSlotView(PcCompatibility.Key(slot), PcCompatibility.Label(slot), picked.GetValueOrDefault(slot), choices);
        }).ToArray();

        var active = slots.Any(slot => slot.Key == activeSlot) ? activeSlot :
            fit.Checks.FirstOrDefault(check => check.Code == "gpu-length") is not null ? "gpu" :
            slots.FirstOrDefault(slot => slot.Selected is null)?.Key ?? "case";
        var shareUrl = "/rap-pc?cauHinh=" + string.Join(",", codes);
        var presets = catalog.Presets.Select(preset => preset with { AssemblyRecord = null, GpuPowerCableFits = null }).ToArray();
        var view = new PcBuildView(catalog.Demo, slots, presets, fit,
            picked.Values.Sum(offer => offer.Price), shareUrl, active, quote, notice, purchaseMessage);
        return new Build(view, quote is null ? null : proposed, quoteLines.ToArray());
    }
}
